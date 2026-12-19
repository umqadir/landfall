using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEditor.XR.OpenXR;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR.Hands.OpenXR;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features;
using UnityEngine.XR.OpenXR.Features.Interactions;
using UnityEngine.XR.OpenXR.Features.Meta;
using UnityEngine.XR.OpenXR.Features.MetaQuestSupport;

namespace Landfall.Editor
{
    /// <summary>
    /// Applies every project setting Landfall depends on. Idempotent: a second run changes nothing.
    /// -executeMethod Landfall.Editor.ProjectSetup.Apply
    /// The active build target is left alone (Standalone for editor work); Android settings are set per target.
    /// </summary>
    public static partial class ProjectSetup
    {
        public const string ProductName = "Landfall";
        public const string CompanyName = "qqlab";
        public const string ApplicationId = "io.qqlab.landfall";
        public const string Version = "0.1.0";

        public const string SettingsFolder = "Assets/Landfall/Settings";
        public const string PipelineAssetPath = SettingsFolder + "/Quest_RPAsset.asset";
        public const string RendererAssetPath = SettingsFolder + "/Quest_Renderer.asset";
        public const string PlaceholderFolder = "Assets/Landfall/Art/Resources/LandfallPlaceholder";
        public const string XRGeneralSettingsPath = "Assets/XR/XRGeneralSettingsPerBuildTarget.asset";
        public const string QualityLevelName = "Quest";

        const string OpenXRLoaderType = "UnityEngine.XR.OpenXR.OpenXRLoader";
        const string InputActionsConfigKey = "com.unity.input.settings.actions";
        const string SimulatorSettingsType = "UnityEngine.XR.Interaction.Toolkit.Inputs.Simulation.XRDeviceSimulatorSettings, Unity.XR.Interaction.Toolkit";
        const string SimulatorPrefabName = "XR Interaction Simulator";

        static readonly List<string> s_Changes = new List<string>();

        public static void Apply()
        {
            s_Changes.Clear();
            ApplyPlayer();
            ApplyAndroid();
            var pipeline = ApplyRenderPipeline();
            ApplyQuality(pipeline);
            ApplyPlaceholderMaterials();
            ApplyInstrumentMaterials();
            ApplyStaticFontGlyphs();
            ApplyXRManagement();
            ApplyOpenXR();
            ApplySimulator();
            ApplyEditorBuildConfig();
            AssetDatabase.SaveAssets();

            var summary = s_Changes.Count == 0 ? "no changes" : $"{s_Changes.Count} change(s): {string.Join("; ", s_Changes)}";
            Debug.Log($"[Landfall] ProjectSetup.Apply: {summary}. Splash screen shown: {PlayerSettings.SplashScreen.show}.");
            LogOpenXRValidation();
        }

        // ---------------------------------------------------------------- player

        static void ApplyPlayer()
        {
            Set("productName", PlayerSettings.productName, ProductName, v => PlayerSettings.productName = v);
            Set("companyName", PlayerSettings.companyName, CompanyName, v => PlayerSettings.companyName = v);
            Set("bundleVersion", PlayerSettings.bundleVersion, Version, v => PlayerSettings.bundleVersion = v);
            Set("serializationMode", EditorSettings.serializationMode, SerializationMode.ForceText, v => EditorSettings.serializationMode = v);
            Set("metaFiles", VersionControlSettings.mode, "Visible Meta Files", v => VersionControlSettings.mode = v);
            Set("colorSpace", PlayerSettings.colorSpace, ColorSpace.Linear, v => PlayerSettings.colorSpace = v);
            Set("orientation", PlayerSettings.defaultInterfaceOrientation, UIOrientation.LandscapeLeft, v => PlayerSettings.defaultInterfaceOrientation = v);
            Set("splash", PlayerSettings.SplashScreen.show, false, v => PlayerSettings.SplashScreen.show = v);
            Set("splashLogo", PlayerSettings.SplashScreen.showUnityLogo, false, v => PlayerSettings.SplashScreen.showUnityLogo = v);

            // Active input handling has no public setter: 1 = Input System package only.
            var player = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset")[0]);
            SetInt(player, "activeInputHandler", 1);
            player.ApplyModifiedPropertiesWithoutUndo();
        }

        static void ApplyAndroid()
        {
            var android = NamedBuildTarget.Android;
            Set("android.appId", PlayerSettings.GetApplicationIdentifier(android), ApplicationId, v => PlayerSettings.SetApplicationIdentifier(android, v));
            Set("android.versionCode", PlayerSettings.Android.bundleVersionCode, 1, v => PlayerSettings.Android.bundleVersionCode = v);
            Set("android.arch", PlayerSettings.Android.targetArchitectures, AndroidArchitecture.ARM64, v => PlayerSettings.Android.targetArchitectures = v);
            Set("android.backend", PlayerSettings.GetScriptingBackend(android), ScriptingImplementation.IL2CPP, v => PlayerSettings.SetScriptingBackend(android, v));
            Set("android.autoGraphicsApi", PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.Android), false, v => PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, v));
            var apis = PlayerSettings.GetGraphicsAPIs(BuildTarget.Android);
            if (apis.Length != 1 || apis[0] != GraphicsDeviceType.Vulkan)
            {
                PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.Vulkan });
                s_Changes.Add("android.graphicsApis=Vulkan");
            }
            // Quest 3: min API 32 (Android 12L); target 34 is what Meta's store expects and the bundled SDK has.
            Set("android.minSdk", PlayerSettings.Android.minSdkVersion, AndroidSdkVersions.AndroidApiLevel32, v => PlayerSettings.Android.minSdkVersion = v);
            Set("android.targetSdk", PlayerSettings.Android.targetSdkVersion, AndroidSdkVersions.AndroidApiLevel34, v => PlayerSettings.Android.targetSdkVersion = v);
            Set("android.mtRendering", PlayerSettings.GetMobileMTRendering(android), true, v => PlayerSettings.SetMobileMTRendering(android, v));
            // Required by the OpenXR Meta Quest feature on Unity 6.
            Set("android.entry", PlayerSettings.Android.applicationEntry, AndroidApplicationEntry.GameActivity, v => PlayerSettings.Android.applicationEntry = v);
        }

        // ---------------------------------------------------------------- rendering

        static UniversalRenderPipelineAsset ApplyRenderPipeline()
        {
            EnsureFolder(SettingsFolder);

            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererAssetPath);
            if (renderer == null)
            {
                renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
                AssetDatabase.CreateAsset(renderer, RendererAssetPath);
                s_Changes.Add("created " + RendererAssetPath);
            }
            if (renderer.postProcessData != null)
            {
                renderer.postProcessData = null; // renderer post-processing off
                EditorUtility.SetDirty(renderer);
                s_Changes.Add("renderer.postProcessing=off");
            }
            var r = new SerializedObject(renderer);
            SetInt(r, "m_RenderingMode", (int)RenderingMode.Forward);
            SetInt(r, "m_DepthPrimingMode", (int)DepthPrimingMode.Disabled);
            SetInt(r, "m_IntermediateTextureMode", (int)IntermediateTextureMode.Auto);
            r.ApplyModifiedPropertiesWithoutUndo();

            var asset = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(PipelineAssetPath);
            if (asset == null)
            {
                asset = UniversalRenderPipelineAsset.Create(renderer);
                AssetDatabase.CreateAsset(asset, PipelineAssetPath);
                s_Changes.Add("created " + PipelineAssetPath);
            }
            var a = new SerializedObject(asset);
            SetInt(a, "m_RendererType", 1); // UniversalRenderer
            var list = a.FindProperty("m_RendererDataList");
            if (list.arraySize != 1 || list.GetArrayElementAtIndex(0).objectReferenceValue != renderer)
            {
                list.arraySize = 1;
                list.GetArrayElementAtIndex(0).objectReferenceValue = renderer;
                s_Changes.Add("pipeline.rendererList");
            }
            SetInt(a, "m_DefaultRendererIndex", 0);
            SetBool(a, "m_SupportsHDR", false);
            SetInt(a, "m_MSAA", 4);
            SetFloat(a, "m_RenderScale", 1f);
            SetBool(a, "m_RequireDepthTexture", false);
            SetBool(a, "m_RequireOpaqueTexture", false);
            SetBool(a, "m_UseSRPBatcher", true);
            SetBool(a, "m_MainLightShadowsSupported", true);
            SetInt(a, "m_MainLightShadowmapResolution", 1024);
            SetBool(a, "m_AdditionalLightShadowsSupported", false);
            SetBool(a, "m_SoftShadowsSupported", false);
            SetFloat(a, "m_ShadowDistance", 20f);
            SetInt(a, "m_ShadowCascadeCount", 1);
            a.ApplyModifiedPropertiesWithoutUndo();

            if (GraphicsSettings.defaultRenderPipeline != asset)
            {
                GraphicsSettings.defaultRenderPipeline = asset;
                s_Changes.Add("graphics.defaultPipeline");
            }
            return asset;
        }

        static void ApplyQuality(RenderPipelineAsset pipeline)
        {
            var q = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset")[0]);
            var levels = q.FindProperty("m_QualitySettings");
            if (levels.arraySize != 1)
            {
                // Keep the template's mobile level (index 0) as the base and drop the rest.
                while (levels.arraySize > 1) levels.DeleteArrayElementAtIndex(levels.arraySize - 1);
                s_Changes.Add("quality.levels=1");
            }
            var level = levels.GetArrayElementAtIndex(0);
            SetString(level, "name", QualityLevelName);
            SetObject(level, "customRenderPipeline", pipeline);
            SetInt(level, "vSyncCount", 0); // the XR runtime paces frames
            var excluded = level.FindPropertyRelative("excludedTargetPlatforms");
            if (excluded.arraySize != 0) { excluded.arraySize = 0; s_Changes.Add("quality.excludedPlatforms"); }
            SetInt(q, "m_CurrentQuality", 0);
            var perPlatform = q.FindProperty("m_PerPlatformDefaultQuality");
            for (int i = 0; i < perPlatform.arraySize; i++)
                SetInt(perPlatform.GetArrayElementAtIndex(i), "second", 0);
            q.ApplyModifiedPropertiesWithoutUndo();
        }

        // PLACEHOLDER materials for Landfall.Sky.SkyRoot's stub deck and sea (loaded from Resources).
        static void ApplyPlaceholderMaterials()
        {
            EnsureFolder(PlaceholderFolder);
            EnsureMaterial(PlaceholderFolder + "/Deck.mat", "Universal Render Pipeline/Lit", m =>
            {
                SetMaterialColor(m, "_BaseColor", new Color(0.45f, 0.33f, 0.22f));
                SetMaterialFloat(m, "_Smoothness", 0.15f);
            });
            EnsureMaterial(PlaceholderFolder + "/Sea.mat", "Universal Render Pipeline/Unlit", m =>
                SetMaterialColor(m, "_BaseColor", new Color(0.05f, 0.14f, 0.27f)));
        }

        // ---------------------------------------------------------------- XR

        static void ApplyXRManagement()
        {
            if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey, out XRGeneralSettingsPerBuildTarget perTarget) || perTarget == null)
            {
                perTarget = AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>(XRGeneralSettingsPath);
                if (perTarget == null)
                {
                    EnsureFolder(Path.GetDirectoryName(XRGeneralSettingsPath));
                    perTarget = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                    AssetDatabase.CreateAsset(perTarget, XRGeneralSettingsPath);
                    s_Changes.Add("created " + XRGeneralSettingsPath);
                }
                EditorBuildSettings.AddConfigObject(XRGeneralSettings.k_SettingsKey, perTarget, true);
            }

            if (!perTarget.HasManagerSettingsForBuildTarget(BuildTargetGroup.Android))
            {
                perTarget.CreateDefaultManagerSettingsForBuildTarget(BuildTargetGroup.Android);
                s_Changes.Add("xr.androidSettings");
            }
            var android = perTarget.SettingsForBuildTarget(BuildTargetGroup.Android);
            if (!android.InitManagerOnStart)
            {
                android.InitManagerOnStart = true;
                EditorUtility.SetDirty(android);
                s_Changes.Add("xr.android.initOnStart");
            }
            if (!android.Manager.activeLoaders.Any(l => l != null && l.GetType().FullName == OpenXRLoaderType))
            {
                XRPackageMetadataStore.AssignLoader(android.Manager, OpenXRLoaderType, BuildTargetGroup.Android);
                s_Changes.Add("xr.android.openxrLoader");
            }
            // Standalone (macOS editor play) keeps no XR loader: macOS has no OpenXR runtime; the XR Interaction
            // Simulator drives the rig instead.
        }

        static void ApplyOpenXR()
        {
            var s = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Android);
            if (s == null) throw new InvalidOperationException("OpenXR settings for Android are missing.");
            bool dirty = false;
            Set("openxr.renderMode", s.renderMode, OpenXRSettings.RenderMode.SinglePassInstanced, v => { s.renderMode = v; dirty = true; });
            // Meta recommends depth submission for Quest (positional timewarp, composition layers); 16-bit is the cheap one.
            Set("openxr.depthSubmission", s.depthSubmissionMode, OpenXRSettings.DepthSubmissionMode.Depth16Bit, v => { s.depthSubmissionMode = v; dirty = true; });
            Set("openxr.foveationApi", s.foveatedRenderingApi, OpenXRSettings.BackendFovationApi.SRPFoveation, v => { s.foveatedRenderingApi = v; dirty = true; });
            Set("openxr.latency", s.latencyOptimization, OpenXRSettings.LatencyOptimization.PrioritizeInputPolling, v => { s.latencyOptimization = v; dirty = true; });
            if (dirty) EditorUtility.SetDirty(s);

            Enable<MetaQuestFeature>(s);
            Enable<OculusTouchControllerProfile>(s);
            Enable<MetaQuestTouchPlusControllerProfile>(s);
            Enable<MetaQuestTouchProControllerProfile>(s);
            Enable<HandInteractionProfile>(s);
            Enable<HandTracking>(s);          // XR Hands subsystem; writes oculus.software.handtracking required=false
            Enable<MetaHandTrackingAim>(s);
            Enable<FoveatedRenderingFeature>(s);
            Enable<DisplayUtilitiesFeature>(s); // com.unity.xr.meta-openxr: refresh-rate requests

            // Target Quest 3 ("eureka") and Quest 3S only. Targeting Quest Pro ("cambria") together with the Foveated
            // Rendering feature (which lists XR_META_foveation_eye_tracked) makes the OpenXR manifest step declare
            // oculus.software.eye_tracking required=true; Landfall uses fixed foveation and needs no eye tracking.
            var quest = new SerializedObject(s.GetFeature<MetaQuestFeature>());
            var devices = quest.FindProperty("targetDevices");
            for (int i = 0; i < devices.arraySize; i++)
            {
                var d = devices.GetArrayElementAtIndex(i);
                var name = d.FindPropertyRelative("manifestName").stringValue;
                SetBool(d, "enabled", name == "eureka" || name == "quest3s");
            }
            quest.ApplyModifiedPropertiesWithoutUndo();
        }

        static void Enable<T>(OpenXRSettings s) where T : OpenXRFeature
        {
            var f = s.GetFeature<T>();
            if (f == null) throw new InvalidOperationException($"OpenXR feature {typeof(T).Name} not found for Android.");
            if (f.enabled) return;
            f.enabled = true;
            EditorUtility.SetDirty(f);
            s_Changes.Add("openxr+" + typeof(T).Name);
        }

        // XRI: instantiate the XR Interaction Simulator automatically in editor play mode only.
        static void ApplySimulator()
        {
            var type = Type.GetType(SimulatorSettingsType, true);
            var settings = (ScriptableObject)type.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy).GetValue(null);
            var prefabPath = AssetDatabase.FindAssets(SimulatorPrefabName + " t:Prefab", new[] { "Assets/Samples" })
                .Select(AssetDatabase.GUIDToAssetPath)
                .FirstOrDefault(p => Path.GetFileNameWithoutExtension(p) == SimulatorPrefabName);
            if (prefabPath == null)
                throw new InvalidOperationException("XR Interaction Simulator prefab not found; run Landfall.Editor.SampleImport.ImportAll first.");
            var so = new SerializedObject(settings);
            SetBool(so, "m_AutomaticallyInstantiateSimulatorPrefab", true);
            SetBool(so, "m_AutomaticallyInstantiateInEditorOnly", true);
            SetBool(so, "m_UseClassic", false);
            SetObject(so, "m_SimulatorPrefab", AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath));
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // The template's project-wide input actions asset was deleted; XRI's own action assets are used instead.
        static void ApplyEditorBuildConfig()
        {
            if (EditorBuildSettings.GetConfigObjectNames().Contains(InputActionsConfigKey)
                && (!EditorBuildSettings.TryGetConfigObject(InputActionsConfigKey, out UnityEngine.Object actions) || actions == null))
            {
                EditorBuildSettings.RemoveConfigObject(InputActionsConfigKey);
                s_Changes.Add("removed stale project-wide input actions");
            }
        }

        // Some Meta Quest rules read EditorUserBuildSettings.selectedBuildTargetGroup, so select Android (the
        // Build Settings selection only; the active target is not switched) while the rules run.
        static void LogOpenXRValidation()
        {
            var issues = new List<OpenXRFeature.ValidationRule>();
            var selected = EditorUserBuildSettings.selectedBuildTargetGroup;
            try
            {
                EditorUserBuildSettings.selectedBuildTargetGroup = BuildTargetGroup.Android;
                OpenXRProjectValidation.GetCurrentValidationIssues(issues, BuildTargetGroup.Android);
            }
            finally
            {
                EditorUserBuildSettings.selectedBuildTargetGroup = selected;
            }
            foreach (var i in issues)
                Debug.Log($"[Landfall] OpenXR Android validation ({(i.error ? "error" : "warning")}): {i.message}");
            Debug.Log($"[Landfall] OpenXR Android validation: {issues.Count} open issue(s).");
        }

        // ---------------------------------------------------------------- helpers

        static void Set<T>(string what, T current, T desired, Action<T> apply)
        {
            if (EqualityComparer<T>.Default.Equals(current, desired)) return;
            apply(desired);
            s_Changes.Add($"{what}={desired}");
        }

        static SerializedProperty Find(SerializedObject so, string path) =>
            so.FindProperty(path) ?? throw new InvalidOperationException($"{so.targetObject.name}: property {path} not found.");

        static SerializedProperty Find(SerializedProperty p, string path) =>
            p.FindPropertyRelative(path) ?? throw new InvalidOperationException($"{p.propertyPath}: property {path} not found.");

        static void SetInt(SerializedObject so, string path, int v) => SetInt(Find(so, path), v);
        static void SetInt(SerializedProperty parent, string path, int v) => SetInt(Find(parent, path), v);
        static void SetInt(SerializedProperty p, int v)
        {
            if (p.intValue == v) return;
            p.intValue = v;
            s_Changes.Add($"{p.serializedObject.targetObject.name}.{p.propertyPath}={v}");
        }

        static void SetBool(SerializedObject so, string path, bool v) => SetBool(Find(so, path), v);
        static void SetBool(SerializedProperty parent, string path, bool v) => SetBool(Find(parent, path), v);
        static void SetBool(SerializedProperty p, bool v)
        {
            if (p.boolValue == v) return;
            p.boolValue = v;
            s_Changes.Add($"{p.serializedObject.targetObject.name}.{p.propertyPath}={v}");
        }

        static void SetFloat(SerializedObject so, string path, float v)
        {
            var p = Find(so, path);
            if (Mathf.Approximately(p.floatValue, v)) return;
            p.floatValue = v;
            s_Changes.Add($"{so.targetObject.name}.{path}={v}");
        }

        static void SetString(SerializedProperty parent, string path, string v)
        {
            var p = Find(parent, path);
            if (p.stringValue == v) return;
            p.stringValue = v;
            s_Changes.Add($"{p.propertyPath}={v}");
        }

        static void SetObject(SerializedObject so, string path, UnityEngine.Object v) => SetObject(Find(so, path), v);
        static void SetObject(SerializedProperty parent, string path, UnityEngine.Object v) => SetObject(Find(parent, path), v);
        static void SetObject(SerializedProperty p, UnityEngine.Object v)
        {
            if (p.objectReferenceValue == v) return;
            p.objectReferenceValue = v;
            s_Changes.Add($"{p.serializedObject.targetObject.name}.{p.propertyPath}={(v != null ? v.name : "null")}");
        }

        static void EnsureMaterial(string path, string shaderName, Action<Material> configure)
        {
            var shader = Shader.Find(shaderName) ?? throw new InvalidOperationException($"Shader {shaderName} not found.");
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null)
            {
                m = new Material(shader);
                AssetDatabase.CreateAsset(m, path);
                s_Changes.Add("created " + path);
            }
            else if (m.shader != shader)
            {
                m.shader = shader;
                s_Changes.Add(path + ".shader");
            }
            configure(m);
            EditorUtility.SetDirty(m);
        }

        static void SetMaterialColor(Material m, string prop, Color c)
        {
            if (m.GetColor(prop) == c) return;
            m.SetColor(prop, c);
            s_Changes.Add($"{m.name}.{prop}");
        }

        static void SetMaterialFloat(Material m, string prop, float v)
        {
            if (Mathf.Approximately(m.GetFloat(prop), v)) return;
            m.SetFloat(prop, v);
            s_Changes.Add($"{m.name}.{prop}");
        }

        internal static void EnsureFolder(string path)
        {
            path = path.Replace('\\', '/');
            if (AssetDatabase.IsValidFolder(path)) return;
            var parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
