using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.XR.Management;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.Hands.OpenXR;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features;
using UnityEngine.XR.OpenXR.Features.MetaQuestSupport;

namespace Landfall.Editor.Build
{
    /// <summary>
    /// Quest 3 APK build. Run by tools/build-quest.sh in the Android shadow project:
    /// -buildTarget Android -quit -executeMethod Landfall.Editor.Build.QuestBuild.Run -landfallOut &lt;apk&gt; [-landfallDev]
    /// Applies ProjectSetup, asserts the settings the headset depends on, builds, and exits 1 unless the build succeeded.
    /// </summary>
    public static class QuestBuild
    {
        const string Tag = "[QuestBuild]";
        const string OutArg = "-landfallOut";
        const string DevArg = "-landfallDev";
        const string OpenXRLoaderType = "UnityEngine.XR.OpenXR.OpenXRLoader";

        public static void Run()
        {
            int code;
            try
            {
                code = Build() ? 0 : 1;
            }
            catch (Exception e)
            {
                Debug.LogError($"{Tag} FAIL {e}");
                code = 1;
            }
            Debug.Log($"{Tag} exit {code}");
            BatchExit.Exit(code);
        }

        static bool Build()
        {
            var args = Environment.GetCommandLineArgs();
            int outIndex = Array.IndexOf(args, OutArg);
            if (outIndex < 0 || outIndex + 1 >= args.Length)
                throw new ArgumentException($"{OutArg} <apk path> is required.");
            var apk = Path.GetFullPath(args[outIndex + 1]);
            bool dev = args.Contains(DevArg);

            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
                throw new InvalidOperationException(
                    $"Active build target is {EditorUserBuildSettings.activeBuildTarget}; launch the editor with -buildTarget Android.");

            ProjectSetup.Apply();
            ConfigureBuild(dev);
            var scenes = AssertSettings();

            Directory.CreateDirectory(Path.GetDirectoryName(apk));
            if (File.Exists(apk)) File.Delete(apk);

            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = apk,
                target = BuildTarget.Android,
                targetGroup = BuildTargetGroup.Android,
                options = dev ? BuildOptions.Development | BuildOptions.AllowDebugging : BuildOptions.None,
            };
            Debug.Log($"{Tag} building {(dev ? "development" : "release")} APK -> {apk}; options {options.options}; " +
                      $"signing: {(PlayerSettings.Android.useCustomKeystore ? "custom keystore" : "debug keystore")}");

            var report = BuildPipeline.BuildPlayer(options);
            var summary = report.summary;
            foreach (var step in report.steps)
            foreach (var m in step.messages)
            {
                if (m.type == LogType.Error || m.type == LogType.Exception)
                    Debug.Log($"{Tag} build error [{step.name}]: {m.content}");
                else if (m.type == LogType.Warning)
                    Debug.Log($"{Tag} build warning [{step.name}]: {m.content}");
            }
            Debug.Log($"{Tag} result {summary.result}; errors {summary.totalErrors}, warnings {summary.totalWarnings}; " +
                      $"time {summary.totalTime.TotalSeconds:F0}s; output {summary.outputPath}");
            Debug.Log($"{Tag} splash shown in built player: {PlayerSettings.SplashScreen.show}");

            if (summary.result != BuildResult.Succeeded) return false;
            if (!File.Exists(apk))
            {
                Debug.LogError($"{Tag} build reported success but {apk} does not exist.");
                return false;
            }
            return true;
        }

        // Per-build settings that are not project policy (live only in the shadow project's ProjectSettings).
        static void ConfigureBuild(bool dev)
        {
            var android = NamedBuildTarget.Android;
            EditorUserBuildSettings.buildAppBundle = false;
            EditorUserBuildSettings.exportAsGoogleAndroidProject = false;
            EditorUserBuildSettings.development = dev;
            EditorUserBuildSettings.allowDebugging = dev;
            EditorUserBuildSettings.connectProfiler = false;
            PlayerSettings.Android.splitApplicationBinary = false;
            PlayerSettings.Android.useCustomKeystore = false; // debug keystore until a release key exists
            PlayerSettings.SetIl2CppCompilerConfiguration(android, dev ? Il2CppCompilerConfiguration.Debug : Il2CppCompilerConfiguration.Release);
            // Low strips only what is provably unused; reflection-heavy XR packages stay safe without link.xml.
            PlayerSettings.SetManagedStrippingLevel(android, ManagedStrippingLevel.Low);
            PlayerSettings.stripEngineCode = !dev;
        }

        // Fails loudly when a setting the headset build depends on does not hold after ProjectSetup.Apply().
        static string[] AssertSettings()
        {
            var failures = new List<string>();
            void Check(bool ok, string what)
            {
                Debug.Log($"{Tag} assert {(ok ? "ok  " : "FAIL")} {what}");
                if (!ok) failures.Add(what);
            }

            var android = NamedBuildTarget.Android;
            Check(PlayerSettings.Android.targetArchitectures == AndroidArchitecture.ARM64,
                $"architectures ARM64 only (is {PlayerSettings.Android.targetArchitectures})");
            Check(PlayerSettings.GetScriptingBackend(android) == ScriptingImplementation.IL2CPP,
                $"scripting backend IL2CPP (is {PlayerSettings.GetScriptingBackend(android)})");
            var apis = PlayerSettings.GetGraphicsAPIs(BuildTarget.Android);
            Check(!PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.Android) && apis.Length == 1 && apis[0] == GraphicsDeviceType.Vulkan,
                $"graphics APIs Vulkan only (is {string.Join(",", apis)}, auto {PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.Android)})");
            Check(PlayerSettings.GetApplicationIdentifier(android) == ProjectSetup.ApplicationId,
                $"application id {ProjectSetup.ApplicationId} (is {PlayerSettings.GetApplicationIdentifier(android)})");
            Check(PlayerSettings.Android.minSdkVersion == AndroidSdkVersions.AndroidApiLevel32,
                $"min SDK 32 (is {PlayerSettings.Android.minSdkVersion})");
            Check(PlayerSettings.Android.targetSdkVersion == AndroidSdkVersions.AndroidApiLevel34,
                $"target SDK 34 (is {PlayerSettings.Android.targetSdkVersion})");
            Check(!PlayerSettings.SplashScreen.show, $"splash screen off (show {PlayerSettings.SplashScreen.show})");

            var perTarget = XRGeneralSettingsPerBuildTarget.XRGeneralSettingsForBuildTarget(BuildTargetGroup.Android);
            var loaders = perTarget != null && perTarget.Manager != null
                ? perTarget.Manager.activeLoaders.Where(l => l != null).Select(l => l.GetType().FullName).ToList()
                : new List<string>();
            Check(perTarget != null && perTarget.InitManagerOnStart, "XR initialises on startup for Android");
            Check(loaders.Count == 1 && loaders[0] == OpenXRLoaderType,
                $"Android XR loaders are exactly [OpenXRLoader] (are [{string.Join(", ", loaders)}])");

            var openxr = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Android);
            Check(openxr != null, "OpenXR settings exist for Android");
            if (openxr != null)
            {
                Check(openxr.renderMode == OpenXRSettings.RenderMode.SinglePassInstanced,
                    $"OpenXR stereo rendering single-pass instanced (is {openxr.renderMode})");
                CheckFeature<MetaQuestFeature>(openxr, Check);
                CheckFeature<HandTracking>(openxr, Check);
                CheckFeature<FoveatedRenderingFeature>(openxr, Check);
                var enabled = openxr.GetFeatures().Where(f => f.enabled).Select(f => f.GetType().Name).OrderBy(n => n);
                Debug.Log($"{Tag} OpenXR Android features enabled: {string.Join(", ", enabled)}");
            }

            var scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
            Check(scenes.Length == 1 && scenes[0] == SceneBuilder.ScenePath && File.Exists(SceneBuilder.ScenePath),
                $"build scenes are exactly [{SceneBuilder.ScenePath}] (are [{string.Join(", ", scenes)}])");

            if (failures.Count > 0)
                throw new InvalidOperationException($"{failures.Count} build setting assertion(s) failed: {string.Join("; ", failures)}");
            return scenes;
        }

        static void CheckFeature<T>(OpenXRSettings s, Action<bool, string> check) where T : OpenXRFeature
        {
            var f = s.GetFeature<T>();
            check(f != null && f.enabled, $"OpenXR feature {typeof(T).Name} enabled for Android");
        }
    }
}
