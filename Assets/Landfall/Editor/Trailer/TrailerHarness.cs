using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Landfall.App;
using Landfall.Common;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering.Universal;

namespace Landfall.Editor.Trailer
{
    /// <summary>
    /// Trailer footage, captured in play mode from the running game (tools/trailer.sh):
    /// <c>tools/unity.sh -- -executeMethod Landfall.Editor.Trailer.TrailerHarness.Run -trailerShots all|name,name [-trailerDraft]</c>.
    /// Each take is one play session seeded with its DebugHooks. The XR Interaction Simulator's HMD and controllers are
    /// driven with Input System state events, so every system responds as it does to a player. Time runs at exactly
    /// <see cref="Take.Fps"/> frames per second (<see cref="Time.captureFramerate"/>); each frame of each view is rendered
    /// at 2560x1440 with the pipeline's MSAA and written as a JPEG to artifacts/trailer/shots/&lt;view&gt;/%05d.jpg.
    /// Events (picks, detents, marks, slips, the bell...) are noted per frame in artifacts/trailer/meta/&lt;view&gt;.json,
    /// and artifacts/trailer/shots.json is rebuilt from those after every run. -trailerDraft renders 1280x720 and keeps
    /// every fourth frame, for composing.
    /// </summary>
    [InitializeOnLoad]
    public static class TrailerHarness
    {
        const string ActiveKey = "Landfall.Trailer.Active", PlanKey = "Landfall.Trailer.Plan";
        public const int Width = 2560, Height = 1440, DraftWidth = 1280, DraftHeight = 720, DraftStride = 4, JpegQuality = 95;

        [Serializable]
        class Plan
        {
            public string[] takes;
            public int index;
            public string root;
            public bool draft;
            public bool failed;
        }

        static Plan s_Plan;
        static Runner s_Run;

        static TrailerHarness()
        {
            if (!SessionState.GetBool(ActiveKey, false)) return;
            s_Plan = JsonUtility.FromJson<Plan>(SessionState.GetString(PlanKey, "{}"));
            Subscribe();
        }

        public static void Run()
        {
            try
            {
                var args = Environment.GetCommandLineArgs();
                string list = Arg(args, "-trailerShots") ?? "all";
                var takes = list == "all" ? TrailerShots.All.Select(s => s.Name).ToArray() : list.Split(',').Select(TakeFor).Distinct().ToArray();
                string project = Path.GetDirectoryName(Application.dataPath);
                s_Plan = new Plan { takes = takes, index = 0, root = Path.Combine(project, "artifacts", "trailer"), draft = args.Contains("-trailerDraft") };
                Save();
                SessionState.SetBool(ActiveKey, true);
                EditorSceneManager.OpenScene(SceneBuilder.ScenePath);
                Subscribe();
                // A Game view makes the batch-mode editor render frames (see ShotHarness).
                var gameView = Type.GetType("UnityEditor.GameView,UnityEditor");
                if (Resources.FindObjectsOfTypeAll(gameView).Length == 0) EditorWindow.GetWindow(gameView);
                int settle = 30;
                void Settle()
                {
                    if (--settle > 0) return;
                    EditorApplication.update -= Settle;
                    StartTake();
                }
                EditorApplication.update += Settle;
            }
            catch (Exception e)
            {
                Debug.LogError("[Landfall] Trailer: " + e);
                BatchExit.Exit(2);
            }
        }

        static string Arg(string[] args, string name)
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        /// <summary>The take that writes a view (ghost-circle comes from the scope take).</summary>
        static string TakeFor(string name)
        {
            foreach (var s in TrailerShots.All)
                if (s.Name == name || s.Views.Any(v => v.Name == name)) return s.Name;
            throw new ArgumentException($"no shot or view named '{name}'");
        }

        static void Save() => SessionState.SetString(PlanKey, JsonUtility.ToJson(s_Plan));

        static void Subscribe()
        {
            ShaderUtil.allowAsyncCompilation = false;
            EditorApplication.update -= OnUpdate;
            EditorApplication.update += OnUpdate;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        static TrailerShot Current => TrailerShots.All.First(s => s.Name == s_Plan.takes[s_Plan.index]);

        static void StartTake()
        {
            var shot = Current;
            Debug.Log($"[Landfall] Trailer: take {shot.Name} ({s_Plan.index + 1}/{s_Plan.takes.Length}), hooks {shot.Hooks}");
            DebugHooks.SeedForNextPlay(shot.Hooks);
            s_Run = null;
            EditorApplication.EnterPlaymode();
        }

        static void OnUpdate()
        {
            if (!EditorApplication.isPlaying || EditorApplication.isPaused || s_Plan == null) return;
            if (s_Run == null) s_Run = new Runner(Current, s_Plan.root, s_Plan.draft);
            try
            {
                if (s_Run.Tick()) return;
            }
            catch (Exception e)
            {
                Debug.LogError("[Landfall] Trailer: take " + Current.Name + " failed: " + e);
                s_Plan.failed = true;
                Save();
                s_Run.Abandon();
            }
            EditorApplication.ExitPlaymode();
        }

        static void OnPlayModeChanged(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.EnteredEditMode || !SessionState.GetBool(ActiveKey, false)) return;
            s_Run = null;
            Time.captureFramerate = 0;
            if (++s_Plan.index < s_Plan.takes.Length)
            {
                Save();
                StartTake();
                return;
            }
            DebugHooks.SeedForNextPlay(null);
            SessionState.EraseBool(ActiveKey);
            WriteShotList(s_Plan.root);
            BatchExit.Exit(s_Plan.failed ? 1 : 0);
        }

        // ---------------------------------------------------------------- one take

        sealed class Runner
        {
            enum Phase { Boot, Track, Prepare, Warm, Record, Flush, Done }
            const int WarmFrames = 45;

            readonly TrailerShot m_Shot;
            readonly Take m_Take;
            readonly string m_Root;
            readonly bool m_Draft;
            readonly int m_W, m_H, m_Frames;
            readonly List<Task> m_Writes = new List<Task>();
            Phase m_Phase;
            IEnumerator m_Prepare;
            int m_LastFrame = -1, m_Waited, m_Skips;
            Texture2D m_Readback;
            Camera m_FreeCamera;
            readonly HashSet<string> m_Primed = new HashSet<string>();
            float m_RealStart;

            public Runner(TrailerShot shot, string root, bool draft)
            {
                m_Shot = shot;
                m_Take = new Take(shot);
                m_Root = root;
                m_Draft = draft;
                m_W = draft ? DraftWidth : Width;
                m_H = draft ? DraftHeight : Height;
                m_Frames = shot.FrameCount;
            }

            /// <summary>Once per new player frame. False when the take is over.</summary>
            public bool Tick()
            {
                int f = Time.frameCount;
                if (f == m_LastFrame) return true;
                if (m_Phase == Phase.Record && m_LastFrame >= 0 && f != m_LastFrame + 1) m_Skips++;
                m_LastFrame = f;
                var k = m_Take;
                switch (m_Phase)
                {
                    case Phase.Boot:
                        if (!k.TryBind())
                        {
                            if (++m_Waited > 3000) throw new InvalidOperationException("scene or simulator not up after 3000 frames");
                            return true;
                        }
                        Time.captureFramerate = Take.Fps;
                        k.Send();
                        m_Waited = 0;
                        m_Phase = Phase.Track;
                        return true;

                    case Phase.Track:
                        k.Send();
                        bool up = k.Rig.LeftController != null && k.Rig.LeftController.activeInHierarchy
                                  && k.Rig.RightController != null && k.Rig.RightController.activeInHierarchy
                                  && k.Instruments.Right.Modality == Play.HandModality.Controller
                                  && k.Instruments.Left.Modality == Play.HandModality.Controller;
                        if (!up)
                        {
                            if (++m_Waited > 600) throw new InvalidOperationException("simulated controllers not tracked");
                            return true;
                        }
                        k.MeasureCastOffsets();
                        m_Prepare = Flatten(m_Shot.Prepare(k));
                        m_Phase = Phase.Prepare;
                        return Tick2();

                    case Phase.Prepare:
                        return Tick2();

                    case Phase.Warm:
                        // The first pose held while lighting, shaders and fades settle.
                        k.Poll();
                        if (++m_Waited < WarmFrames)
                        {
                            // The first render of a take comes back black: spend it before recording.
                            if (m_Waited == WarmFrames - 3)
                                foreach (var v in m_Shot.Views) { var rt = Render(v); Save(rt, null); RenderTexture.ReleaseTemporary(rt); }
                            m_Shot.Step(k, 0f);
                            k.Send();
                            return true;
                        }
                        m_Phase = Phase.Record;
                        m_RealStart = Time.realtimeSinceStartup;
                        foreach (var v in m_Shot.Views) PrepareFolder(v.Name);
                        k.Events.Clear();
                        k.Frame = 0;
                        m_Shot.Step(k, 0f);
                        k.Send();
                        return true;

                    case Phase.Record:
                        k.Poll();
                        Capture(k.Frame);
                        if (k.Frame + 1 >= m_Frames)
                        {
                            m_Phase = Phase.Flush;
                            return true;
                        }
                        k.Frame++;
                        m_Shot.Step(k, k.T);
                        k.Send();
                        return true;

                    case Phase.Flush:
                        Task.WaitAll(m_Writes.ToArray());
                        WriteMeta();
                        Debug.Log($"[Landfall] Trailer: take {m_Shot.Name} done, {m_Frames} frames in {Time.realtimeSinceStartup - m_RealStart:F0} s" +
                                  (m_Skips > 0 ? $", {m_Skips} skipped player frames" : ""));
                        Cleanup();
                        m_Phase = Phase.Done;
                        return false;
                }
                return false;
            }

            // Preparing: one coroutine step per frame; when it ends, the first recorded frame's input goes out.
            bool Tick2()
            {
                var k = m_Take;
                k.Poll();
                if (m_Prepare.MoveNext())
                {
                    k.Send();
                    if (++m_Waited > 20000) throw new InvalidOperationException("prepare ran over 20000 frames");
                    return true;
                }
                m_Phase = Phase.Warm;
                m_Waited = 0;
                m_Shot.Step(k, 0f);
                k.Send();
                return true;
            }

            static IEnumerator Flatten(IEnumerator e)
            {
                var stack = new Stack<IEnumerator>();
                stack.Push(e);
                while (stack.Count > 0)
                {
                    var top = stack.Peek();
                    if (!top.MoveNext()) { stack.Pop(); continue; }
                    if (top.Current is IEnumerator inner) { stack.Push(inner); continue; }
                    yield return null;
                }
            }

            public void Abandon() => Cleanup();

            void Cleanup()
            {
                m_Take.Unbind();
                if (m_Readback != null) UnityEngine.Object.DestroyImmediate(m_Readback);
                if (m_FreeCamera != null) UnityEngine.Object.DestroyImmediate(m_FreeCamera.gameObject);
            }

            // ---------------------------------------------------------------- frames

            int FirstFrame(View v) => Mathf.RoundToInt(v.From * Take.Fps);
            int EndFrame(View v) => v.To > 0f ? Mathf.RoundToInt(v.To * Take.Fps) : m_Frames;

            string Folder(string view) => Path.Combine(m_Root, "shots", view);

            void PrepareFolder(string view)
            {
                var dir = Folder(view);
                Directory.CreateDirectory(dir);
                foreach (var f in Directory.GetFiles(dir, "*.jpg")) File.Delete(f);
            }

            void Capture(int frame)
            {
                foreach (var v in m_Shot.Views)
                {
                    int local = frame - FirstFrame(v);
                    if (local < 0 || frame >= EndFrame(v)) continue;
                    if (m_Draft && local % DraftStride != 0) continue;
                    // A view's first render after a while comes back black: spend one first.
                    if (m_Primed.Add(v.Name)) { var p = Render(v); Save(p, null); RenderTexture.ReleaseTemporary(p); }
                    var rt = Render(v);
                    Save(rt, Path.Combine(Folder(v.Name), local.ToString("00000", CultureInfo.InvariantCulture) + ".jpg"));
                    RenderTexture.ReleaseTemporary(rt);
                }
            }

            RenderTexture Render(View v)
            {
                var k = m_Take;
                switch (v.Kind)
                {
                    case View.Source.Head:
                        return RenderCamera(k.Rig.HeadCamera, m_Shot.Fov);
                    case View.Source.Camera:
                        var cam = FreeCamera();
                        var (p, r, fov) = v.Pose != null ? v.Pose(k, k.T) : (k.CamPosition, k.CamRotation, k.CamFov);
                        cam.transform.SetPositionAndRotation(k.ToWorld(p), k.RotToWorld(r));
                        return RenderCamera(cam, fov);
                    default:
                        // A part of the scope texture across the whole frame.
                        var src = k.Scope.Texture;
                        var dst = RenderTexture.GetTemporary(m_W, m_H, 0, GraphicsFormat.R8G8B8A8_SRGB);
                        float w = v.CropWidth, h = w * m_H / m_W * src.width / src.height;
                        Graphics.Blit(src, dst, new Vector2(w, h), new Vector2(0.5f - 0.5f * w, v.CropCentreY - 0.5f * h));
                        return dst;
                }
            }

            RenderTexture RenderCamera(Camera camera, float fov)
            {
                var asset = UniversalRenderPipeline.asset;
                int msaa = camera.allowMSAA && asset != null ? Mathf.Max(1, asset.msaaSampleCount) : 1;
                var desc = new RenderTextureDescriptor(m_W, m_H, GraphicsFormat.R8G8B8A8_SRGB, 24) { msaaSamples = msaa };
                var target = RenderTexture.GetTemporary(desc);
                var resolved = RenderTexture.GetTemporary(m_W, m_H, 0, GraphicsFormat.R8G8B8A8_SRGB);
                var previous = camera.targetTexture;
                float previousFov = camera.fieldOfView;
                try
                {
                    camera.fieldOfView = fov;
                    camera.aspect = m_W / (float)m_H;
                    camera.targetTexture = target;
                    camera.Render();
                    if (msaa > 1) target.ResolveAntiAliasedSurface(resolved);
                    else Graphics.CopyTexture(target, resolved);
                }
                finally
                {
                    camera.targetTexture = previous;
                    camera.fieldOfView = previousFov;
                    camera.ResetAspect();
                    RenderTexture.ReleaseTemporary(target);
                }
                return resolved;
            }

            Camera FreeCamera()
            {
                if (m_FreeCamera != null) return m_FreeCamera;
                var head = m_Take.Rig.HeadCamera;
                var go = new GameObject("Trailer camera") { hideFlags = HideFlags.DontSave };
                m_FreeCamera = go.AddComponent<Camera>();
                m_FreeCamera.CopyFrom(head);
                m_FreeCamera.enabled = false;
                var a = head.GetUniversalAdditionalCameraData();
                var b = m_FreeCamera.GetUniversalAdditionalCameraData();
                b.renderPostProcessing = a.renderPostProcessing;
                b.antialiasing = a.antialiasing;
                b.renderShadows = a.renderShadows;
                return m_FreeCamera;
            }

            void Save(RenderTexture rt, string path)
            {
                if (m_Readback == null || m_Readback.width != rt.width || m_Readback.height != rt.height)
                {
                    if (m_Readback != null) UnityEngine.Object.DestroyImmediate(m_Readback);
                    m_Readback = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false, false);
                }
                var prev = RenderTexture.active;
                RenderTexture.active = rt;
                m_Readback.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0, false);
                RenderTexture.active = prev;
                var bytes = m_Readback.GetRawTextureData<byte>().ToArray();
                var format = m_Readback.graphicsFormat;
                uint w = (uint)rt.width, h = (uint)rt.height;
                if (path == null) return;
                m_Writes.RemoveAll(t => t.IsCompleted);
                if (m_Writes.Count > 16) Task.WaitAny(m_Writes.ToArray());
                m_Writes.Add(Task.Run(() => File.WriteAllBytes(path, ImageConversion.EncodeArrayToJPG(bytes, format, w, h, 0, JpegQuality))));
            }

            // ---------------------------------------------------------------- meta

            void WriteMeta()
            {
                var dir = Path.Combine(m_Root, "meta");
                Directory.CreateDirectory(dir);
                foreach (var v in m_Shot.Views)
                {
                    int first = FirstFrame(v), end = EndFrame(v);
                    var sb = new StringBuilder();
                    sb.Append("{\n");
                    sb.Append($"  \"name\": {Json(v.Name)},\n");
                    sb.Append($"  \"frames\": {end - first},\n");
                    sb.Append($"  \"fps\": {Take.Fps},\n");
                    sb.Append($"  \"resolution\": \"{m_W}x{m_H}\",\n");
                    sb.Append($"  \"source\": {Json(v.Kind == View.Source.Head ? "player's head camera" : v.Kind == View.Source.Camera ? "in-engine third-person camera" : $"sextant scope texture ({CropText(v)})")},\n");
                    sb.Append($"  \"what_happens\": {Json(v.Summary)},\n");
                    sb.Append($"  \"world\": {Json(m_Shot.Hooks)},\n");
                    if (m_Draft) sb.Append($"  \"draft\": true,\n");
                    sb.Append("  \"events\": [");
                    var evs = m_Take.Events.Where(e => e.frame >= first && e.frame < end).OrderBy(e => e.frame).ToList();
                    for (int i = 0; i < evs.Count; i++)
                    {
                        var e = evs[i];
                        sb.Append(i == 0 ? "\n" : ",\n");
                        sb.Append($"    {{\"frame\": {e.frame - first}, \"event\": {Json(e.evt)}" + (e.detail != null ? $", \"detail\": {Json(e.detail)}" : "") + "}");
                    }
                    sb.Append(evs.Count > 0 ? "\n  ]\n}\n" : "]\n}\n");
                    File.WriteAllText(Path.Combine(dir, v.Name + ".json"), sb.ToString());
                }
            }
        }

        static string CropText(View v) => v.CropWidth >= 1f ? "its full width, cropped top and bottom" : $"the middle {v.CropWidth * 100f:F0} percent of its width";

        static string Json(string s) => "\"" + (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n") + "\"";

        /// <summary>artifacts/trailer/shots.json from every view's meta file, in trailer order.</summary>
        static void WriteShotList(string root)
        {
            var dir = Path.Combine(root, "meta");
            var sb = new StringBuilder();
            sb.Append("{\n  \"frame_numbering\": \"frame numbers are 0-based and match the file names in shots/<name>/%05d.jpg\",\n");
            sb.Append("  \"shots\": [");
            bool first = true;
            foreach (var s in TrailerShots.All)
            foreach (var v in s.Views)
            {
                var path = Path.Combine(dir, v.Name + ".json");
                if (!File.Exists(path)) continue;
                var body = File.ReadAllText(path).TrimEnd().Replace("\n", "\n    ");
                sb.Append(first ? "\n    " : ",\n    ").Append(body);
                first = false;
            }
            sb.Append("\n  ]\n}\n");
            File.WriteAllText(Path.Combine(root, "shots.json"), sb.ToString());
        }
    }
}
