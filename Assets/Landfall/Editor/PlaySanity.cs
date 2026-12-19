using System.Collections.Generic;
using System.IO;
using System.Linq;
using Landfall.App;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Simulation;
using UnityEngine.XR.Interaction.Toolkit.Locomotion;

namespace Landfall.Editor
{
    /// <summary>
    /// Batch-mode smoke run: opens Main, enters play mode, runs 120 frames, checks the rig and simulator, exits.
    /// tools/unity.sh -- -executeMethod Landfall.Editor.PlaySanity.Run   (no -quit; do not pass -nographics)
    /// Writes Logs/PlaySanity.txt (and a head-camera view, Logs/PlaySanity.png); exit code 0 when no errors/exceptions were logged in play mode and all checks passed.
    /// </summary>
    [InitializeOnLoad]
    public static class PlaySanity
    {
        public const int Frames = 120;
        public const string ReportPath = "Logs/PlaySanity.txt";
        const string ActiveKey = "Landfall.PlaySanity.Active";
        const string LogKey = "Landfall.PlaySanity.Log";
        const string StartFrameKey = "Landfall.PlaySanity.StartFrame";
        const string ChecksKey = "Landfall.PlaySanity.Checks";

        static PlaySanity()
        {
            if (!SessionState.GetBool(ActiveKey, false)) return;
            Application.logMessageReceived += OnLog;
            EditorApplication.update += OnUpdate;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        public static void Run()
        {
            EditorSceneManager.OpenScene(SceneBuilder.ScenePath);
            SessionState.SetBool(ActiveKey, true);
            SessionState.SetString(LogKey, "");
            SessionState.SetString(ChecksKey, "");
            SessionState.SetInt(StartFrameKey, -1);
            Application.logMessageReceived += OnLog;
            EditorApplication.update += OnUpdate;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
            // Let the editor's own startup work (delay calls such as Search indexing) finish in edit mode first.
            s_EditorUpdatesBeforePlay = 30;
            EditorApplication.update += EnterPlayWhenSettled;
        }

        static int s_EditorUpdatesBeforePlay;

        static void EnterPlayWhenSettled()
        {
            if (--s_EditorUpdatesBeforePlay > 0) return;
            EditorApplication.update -= EnterPlayWhenSettled;
            EditorApplication.EnterPlaymode();
        }

        static void OnLog(string message, string stack, LogType type)
        {
            if (type == LogType.Log) return;
            // Messages logged outside play mode (editor startup, domain reload) are listed but do not fail the run.
            var line = $"{(EditorApplication.isPlaying ? "" : "[edit mode] ")}{type}: {message.Split('\n')[0]}";
            if (type == LogType.Exception || type == LogType.Error || type == LogType.Assert)
                line += " | " + stack.Split('\n').FirstOrDefault();
            SessionState.SetString(LogKey, SessionState.GetString(LogKey, "") + line + "\n");
        }

        static void OnUpdate()
        {
            if (!EditorApplication.isPlaying || EditorApplication.isPaused) return;
            int start = SessionState.GetInt(StartFrameKey, -1);
            if (start < 0) { SessionState.SetInt(StartFrameKey, Time.frameCount); return; }
            if (Time.frameCount - start < Frames) return;

            SessionState.SetString(ChecksKey, string.Join("\n", Inspect()));
            SessionState.SetInt(StartFrameKey, int.MaxValue / 2); // inspect once
            EditorApplication.ExitPlaymode();
        }

        static IEnumerable<string> Inspect()
        {
            string Check(bool ok, string what) => (ok ? "PASS " : "FAIL ") + what;
            var b = Bootstrap.Instance;
            var rig = b != null ? b.Rig : null;
            yield return Check(b != null, "Bootstrap.Instance exists");
            yield return Check(rig != null && rig.Origin != null && rig.Head != null && rig.HeadCamera != null
                               && rig.LeftHand != null && rig.RightHand != null && rig.InteractionManager != null,
                "Bootstrap.Instance.Rig fully populated");
            if (rig != null)
                yield return $"INFO rig: origin={rig.Origin?.name} head={rig.Head?.name} left={rig.LeftHand?.name} right={rig.RightHand?.name} manager={rig.InteractionManager?.name} head y={rig.Head?.position.y:F3}";
            yield return Check(b != null && b.Sky != null && b.Play != null, "SkyRoot and PlayRoot installed");
            var sims = Object.FindObjectsByType<XRInteractionSimulator>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            yield return Check(sims.Length == 1, $"XR Interaction Simulator present ({sims.Length})");
            int loco = Object.FindObjectsByType<LocomotionProvider>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length
                       + Object.FindObjectsByType<LocomotionMediator>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length
                       + Object.FindObjectsByType<XRBodyTransformer>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length;
            yield return Check(loco == 0, $"no locomotion components ({loco})");
            if (rig != null) yield return "INFO view: " + Snapshot(rig.HeadCamera);
            yield return $"INFO frames={Time.frameCount} realtime={Time.realtimeSinceStartup:F1}s";
        }

        // Renders the head camera once into Logs/PlaySanity.png (a quick look, not the screenshot harness).
        static string Snapshot(Camera camera)
        {
            const int w = 960, h = 540;
            var rt = RenderTexture.GetTemporary(w, h, 24);
            var previousTarget = camera.targetTexture;
            var previousActive = RenderTexture.active;
            camera.targetTexture = rt;
            camera.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            camera.targetTexture = previousTarget;
            RenderTexture.active = previousActive;
            RenderTexture.ReleaseTemporary(rt);
            var path = Path.ChangeExtension(ReportPath, ".png");
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            return path;
        }

        static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.EnteredEditMode || !SessionState.GetBool(ActiveKey, false)) return;
            if (SessionState.GetInt(StartFrameKey, -1) < 0) return; // edit mode before play started

            var log = SessionState.GetString(LogKey, "");
            var checks = SessionState.GetString(ChecksKey, "");
            SessionState.EraseBool(ActiveKey);
            var lines = log.Split('\n');
            int errors = lines.Count(l => l.StartsWith("Error") || l.StartsWith("Exception") || l.StartsWith("Assert"));
            int warnings = lines.Count(l => l.StartsWith("Warning"));
            int editMode = lines.Count(l => l.StartsWith("[edit mode]"));
            bool failed = errors > 0 || checks.Contains("FAIL") || checks.Length == 0;
            var report = $"{(failed ? "FAIL" : "PASS")} play-mode errors={errors} warnings={warnings}; edit-mode messages={editMode}\n{checks}\n--- log (warnings and above) ---\n{log}";
            Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
            File.WriteAllText(ReportPath, report);
            Debug.Log("[Landfall] PlaySanity:\n" + report);
            BatchExit.Exit(failed ? 1 : 0);
        }
    }
}
