using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Landfall.App;
using Landfall.Common;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering.Universal;
using TrackedPoseDriver = UnityEngine.InputSystem.XR.TrackedPoseDriver;

namespace Landfall.Editor
{
    /// <summary>
    /// Screenshot harness behind tools/shot.sh: opens Main, enters play mode with the shot's DebugHooks seeded
    /// (so they are set before Bootstrap.Awake), poses the player's head camera, renders it through the URP
    /// pipeline into an sRGB RenderTexture with the pipeline's MSAA and saves a PNG.
    /// tools/unity.sh -- -executeMethod Landfall.Editor.ShotHarness.Run -landfallShotPlan plan.json
    /// Consecutive shots with the same hooks share one play session. Writes a tab-separated result file
    /// (plan.resultPath) that tools/lib/shot-plan.py reads; exit code 0 when everything passed.
    /// </summary>
    [InitializeOnLoad]
    public static partial class ShotHarness
    {
        public const string PlanArgument = "-landfallShotPlan";

        const string ActiveKey = "Landfall.Shot.Active";
        const string PlanKey = "Landfall.Shot.Plan";
        const string GroupKey = "Landfall.Shot.Group";
        const string FailedKey = "Landfall.Shot.Failed";

        [Serializable]
        public class ShotSpec
        {
            public string name;
            public string path;
            public float yaw, pitch, fov = 96f, eyeHeight = 1.6f;
            public int width = 1920, height = 1080, frames = 30;
            public string hooks = "";
            public bool controllers = true;
        }

        [Serializable]
        public class ShotPlan
        {
            public ShotSpec[] shots;
            public string resultPath;
            public bool stereo;   // Mock HMD single-pass instanced; see ShotStereo.cs
        }

        static ShotPlan s_Plan;
        static int s_EditorUpdatesBeforePlay;
        static int s_Shot = -1;      // index into the current group, -1 before the session starts
        static int s_ShotStartFrame;
        static bool s_Exiting;
        static int s_CompileWaitFrames;

        static ShotHarness()
        {
            if (!SessionState.GetBool(ActiveKey, false)) return;
            s_Plan = LoadPlan(SessionState.GetString(PlanKey, ""));
            Subscribe();
        }

        public static void Run()
        {
            try
            {
                var args = Environment.GetCommandLineArgs();
                int i = Array.IndexOf(args, PlanArgument);
                if (i < 0 || i + 1 >= args.Length) throw new ArgumentException($"missing {PlanArgument} <plan.json>");
                var planPath = Path.GetFullPath(args[i + 1]);
                s_Plan = LoadPlan(planPath);
                if (s_Plan.shots == null || s_Plan.shots.Length == 0) throw new ArgumentException("plan has no shots");
                File.WriteAllText(s_Plan.resultPath, "");
                EditorSceneManager.OpenScene(SceneBuilder.ScenePath);
                SessionState.SetBool(ActiveKey, true);
                SessionState.SetString(PlanKey, planPath);
                SessionState.SetInt(GroupKey, 0);
                SessionState.SetBool(FailedKey, false);
                Subscribe();
                // Without a Game view the batch-mode editor renders no frames of its own, the XR display never starts a
                // frame, and XRInputModalityManager never switches to the (tracked) simulated controllers.
                var gameView = Type.GetType("UnityEditor.GameView,UnityEditor");
                if (Resources.FindObjectsOfTypeAll(gameView).Length == 0) EditorWindow.GetWindow(gameView);
                // Let the editor's startup work (Search indexing and other delay calls) finish in edit mode first.
                s_EditorUpdatesBeforePlay = 30;
                EditorApplication.update += EnterPlayWhenSettled;
            }
            catch (Exception e)
            {
                Debug.LogError("[Landfall] Shot: " + e);
                BatchExit.Exit(2);
            }
        }

        static ShotPlan LoadPlan(string path) => JsonUtility.FromJson<ShotPlan>(File.ReadAllText(path));

        static void Subscribe()
        {
            // Render every shader variant before drawing with it, instead of the editor's cyan placeholder.
            ShaderUtil.allowAsyncCompilation = false;
            Application.logMessageReceived += OnLog;
            EditorApplication.update += OnUpdate;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        // Groups of consecutive shots that share the same hooks; one play session each.
        static List<List<int>> Groups()
        {
            var groups = new List<List<int>>();
            for (int i = 0; i < s_Plan.shots.Length; i++)
            {
                if (i == 0 || s_Plan.shots[i].hooks != s_Plan.shots[i - 1].hooks) groups.Add(new List<int>());
                groups[groups.Count - 1].Add(i);
            }
            return groups;
        }

        static int Group => SessionState.GetInt(GroupKey, 0);

        static void EnterPlayWhenSettled()
        {
            if (--s_EditorUpdatesBeforePlay > 0) return;
            EditorApplication.update -= EnterPlayWhenSettled;
            StartSession();
        }

        static void StartSession()
        {
            var hooks = s_Plan.shots[Groups()[Group][0]].hooks;
            // Applied by DebugHooks at SubsystemRegistration, i.e. before the scene loads and Bootstrap.Awake runs.
            DebugHooks.SeedForNextPlay(hooks);
            s_Shot = -1;
            s_Exiting = false;
            EditorApplication.EnterPlaymode();
        }

        static void Result(params object[] fields) =>
            File.AppendAllText(s_Plan.resultPath, string.Join("\t", fields.Select(f => Convert.ToString(f, CultureInfo.InvariantCulture)
                .Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' '))) + "\n");

        static void OnLog(string message, string stack, LogType type)
        {
            if (type == LogType.Log || s_Plan == null) return;
            bool error = type == LogType.Exception || type == LogType.Error || type == LogType.Assert;
            var line = $"{type}: {message.Split('\n')[0]}";
            if (error) line += " | " + (stack ?? "").Split('\n').FirstOrDefault();
            // Only messages logged while playing fail the session; edit-mode messages are reported.
            string kind = EditorApplication.isPlaying ? (error ? "ERROR" : "WARN") : "EDIT";
            Result(kind, Group, line);
            if (kind == "ERROR") SessionState.SetBool(FailedKey, true);
        }

        static void OnUpdate()
        {
            if (!EditorApplication.isPlaying || EditorApplication.isPaused || s_Exiting) return;
            var group = Groups()[Group];
            try
            {
                if (s_Shot < 0)
                {
                    if (Bootstrap.Instance == null) return;
                    if (s_Plan.stereo) StartStereo(s_Plan.shots[group[0]]);
                    BeginShot(0);
                    return;
                }
                var spec = s_Plan.shots[group[s_Shot]];
                ApplyPose(spec);
                if (Time.frameCount - s_ShotStartFrame < spec.frames) return;
                // Shader variants still compiling draw as the editor's cyan placeholder: wait, then a few frames more.
                if (ShaderUtil.anythingCompiling)
                {
                    if (++s_CompileWaitFrames > 3000) throw new InvalidOperationException("shaders still compiling after 3000 frames");
                    s_ShotStartFrame = Time.frameCount - spec.frames + 3;
                    return;
                }
                if (s_Plan.stereo)
                {
                    if (!StereoEyesReady()) return;
                    CaptureStereo(spec);
                }
                else Capture(spec);
                if (s_Shot + 1 < group.Count) { BeginShot(s_Shot + 1); return; }
            }
            catch (Exception e)
            {
                Result("ERROR", Group, "harness: " + e.ToString().Replace("\n", " | "));
                SessionState.SetBool(FailedKey, true);
            }
            s_Exiting = true;
            Application.onBeforeRender -= OnBeforeRender;
            StopStereo();
            EditorApplication.ExitPlaymode();
        }

        static void BeginShot(int index)
        {
            s_Shot = index;
            s_ShotStartFrame = Time.frameCount;
            var camera = Bootstrap.Instance.Rig.HeadCamera;
            // Stereo: Mock HMD adds its own XR HMD device, which the head's pose driver would also follow, so the camera
            // is placed directly there. Mono keeps the pose driver and moves the simulated HMD (see ShotPose.cs).
            if (s_Plan.stereo)
                foreach (var driver in camera.GetComponents<TrackedPoseDriver>()) driver.enabled = false;
            // Screen-space-camera canvases would draw into the head camera's image; overlay ones never reach a target texture.
            foreach (var canvas in UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None))
                if (canvas.isRootCanvas && canvas.renderMode == RenderMode.ScreenSpaceCamera) canvas.enabled = false;
            Application.onBeforeRender -= OnBeforeRender;
            Application.onBeforeRender += OnBeforeRender;
            if (s_Plan.stereo) BeginStereoShot(camera, CurrentSpec);
            ApplyPose(CurrentSpec);
        }

        static ShotSpec CurrentSpec => s_Shot < 0 ? null : s_Plan.shots[Groups()[Group][s_Shot]];

        static void OnBeforeRender()
        {
            var spec = CurrentSpec;
            if (spec != null && EditorApplication.isPlaying && Bootstrap.Instance != null) ApplyPose(spec);
        }

        // Eye at eyeHeight above the rig origin (the deck top), yaw clockwise from +Z, pitch positive up.
        static void ApplyPose(ShotSpec spec)
        {
            DriveSimulator(spec);
            if (!spec.controllers) HideControllers();
            var camera = Bootstrap.Instance.Rig.HeadCamera;
            // DebugHooks cam.pos / cam.look (BoatRoot space) replace the yaw/pitch/eye-height pose when set.
            bool hooked = Landfall.Play.KitDebug.TryGetCameraPose(out var hookPosition, out var hookRotation);
            if (hooked) camera.transform.SetPositionAndRotation(hookPosition, hookRotation);
            if (s_Plan.stereo)
            {
                if (!hooked)
                {
                    var (position, rotation) = TargetPose(spec);
                    camera.transform.SetPositionAndRotation(position, rotation);
                }
                return; // the XR display supplies the eye projections
            }
            camera.fieldOfView = spec.fov;
            camera.aspect = spec.width / (float)spec.height;
        }

        static void Capture(ShotSpec spec)
        {
            var camera = Bootstrap.Instance.Rig.HeadCamera;
            var asset = UniversalRenderPipeline.asset;
            if (asset == null) throw new InvalidOperationException("the active render pipeline is not URP");
            int msaa = camera.allowMSAA ? Mathf.Max(1, asset.msaaSampleCount) : 1;
            ApplyPose(spec);

            // URP renders a camera with a target texture at that texture's MSAA count, so match the pipeline's.
            var desc = new RenderTextureDescriptor(spec.width, spec.height, GraphicsFormat.R8G8B8A8_SRGB, 24) { msaaSamples = msaa };
            var target = new RenderTexture(desc) { name = "Shot target" };
            var resolved = new RenderTexture(spec.width, spec.height, 0, GraphicsFormat.R8G8B8A8_SRGB) { name = "Shot resolved" };
            target.Create();
            resolved.Create();
            var previousTarget = camera.targetTexture;
            var previousActive = RenderTexture.active;
            var tex = new Texture2D(spec.width, spec.height, TextureFormat.RGB24, false, false);
            try
            {
                camera.targetTexture = target;
                camera.Render();
                if (msaa > 1) target.ResolveAntiAliasedSurface(resolved);
                else Graphics.CopyTexture(target, resolved);
                RenderTexture.active = resolved;
                tex.ReadPixels(new Rect(0, 0, spec.width, spec.height), 0, 0, false);
                tex.Apply(false);
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                target.Release();
                resolved.Release();
                UnityEngine.Object.DestroyImmediate(target);
                UnityEngine.Object.DestroyImmediate(resolved);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(spec.path));
            File.WriteAllBytes(spec.path, tex.EncodeToPNG());
            var stats = Stats(tex.GetPixels32(), spec.width, spec.height);
            UnityEngine.Object.DestroyImmediate(tex);

            var bg = (Color32)camera.backgroundColor;
            var hooks = string.Join(";", DebugHooks.All.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).Select(kv => kv.Key + "=" + kv.Value));
            Debug.Log($"[Landfall] Shot {spec.name}: DebugHooks.All = {{{hooks}}} UtcOverride={DebugHooks.UtcOverride?.ToString("o", CultureInfo.InvariantCulture) ?? "null"} LatitudeDeg={DebugHooks.LatitudeDeg?.ToString("R", CultureInfo.InvariantCulture) ?? "null"} LongitudeDeg={DebugHooks.LongitudeDeg?.ToString("R", CultureInfo.InvariantCulture) ?? "null"}");

            var problems = new List<string>();
            if (PoseProblem(spec) is string poseProblem) problems.Add(poseProblem);
            foreach (var expected in SplitHooks(spec.hooks))
                if (!DebugHooks.TryGet(expected.Key, out _)) problems.Add($"DebugHooks lost '{expected.Key}'");
            if (stats.distinct < 2) problems.Add($"single flat colour ({stats.distinct} distinct colours)");
            if (stats.magenta > stats.total / 1000) problems.Add($"{stats.magenta} magenta pixels (error shader?)");
            if (stats.cyan > stats.total / 1000) problems.Add($"{stats.cyan} pure cyan pixels (shader-compiling placeholder?)");
            if (stats.black == stats.total) problems.Add("all black");

            Result("SHOT", Group, spec.name, problems.Count == 0 ? "PASS" : "FAIL", spec.path,
                $"distinct={stats.distinct} magenta={stats.magenta} cyan={stats.cyan} black={stats.black} top-centre=({stats.top.r},{stats.top.g},{stats.top.b}) " +
                $"clear-srgb8=({bg.r},{bg.g},{bg.b}) msaa={msaa} fov={spec.fov} {spec.width}x{spec.height} frame={Time.frameCount}" +
                (problems.Count > 0 ? " problems: " + string.Join("; ", problems) : ""));
            Result("HOOKS", Group, spec.name, hooks);
            if (problems.Count > 0) SessionState.SetBool(FailedKey, true);
        }

        static IEnumerable<KeyValuePair<string, string>> SplitHooks(string list) =>
            (list ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(item => { int eq = item.IndexOf('='); return new KeyValuePair<string, string>(eq < 0 ? item : item.Substring(0, eq), eq < 0 ? "true" : item.Substring(eq + 1)); });

        internal static (int total, int distinct, int magenta, int cyan, int black, Color32 top) Stats(Color32[] px, int w, int h)
        {
            var colours = new HashSet<int>();
            int magenta = 0, cyan = 0, black = 0;
            foreach (var c in px)
            {
                colours.Add(c.r << 16 | c.g << 8 | c.b);
                if (c.r > 240 && c.g < 16 && c.b > 240) magenta++;
                if (c.r == 0 && c.g == 255 && c.b == 255) cyan++;
                if (c.r < 4 && c.g < 4 && c.b < 4) black++;
            }
            // Texture rows are bottom-up: the last row is the top of the image.
            return (px.Length, colours.Count, magenta, cyan, black, px[(h - 1) * w + w / 2]);
        }

        static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.EnteredEditMode || !SessionState.GetBool(ActiveKey, false)) return;
            Application.onBeforeRender -= OnBeforeRender;
            int next = Group + 1;
            if (next < Groups().Count)
            {
                SessionState.SetInt(GroupKey, next);
                StartSession();
                return;
            }
            bool failed = SessionState.GetBool(FailedKey, false);
            DebugHooks.SeedForNextPlay(null);
            SessionState.EraseBool(ActiveKey);
            Result("DONE", Group, failed ? "FAIL" : "PASS");
            BatchExit.Exit(failed ? 1 : 0);
        }
    }
}
