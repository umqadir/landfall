using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Landfall.App;
using Landfall.Common;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.XR;
using UnityEngine.XR.Management;

namespace Landfall.Editor
{
    // tools/shot.sh --stereo: runs the shot with the Mock HMD XR display in single-pass instanced mode and saves
    // both slices of the real XR eye texture side by side (left | right). The loader is created in memory and
    // initialised/started by hand for this play session only (no XRManagerSettings: in play mode it refuses loaders
    // that were not registered in edit mode); no XR settings asset is touched. Mock HMD types are reached
    // by reflection so this assembly compiles without com.unity.xr.mock-hmd (shot.sh adds it in a stereo copy).
    public static partial class ShotHarness
    {
        const string MockAssembly = "Unity.XR.MockHMD";

        static XRLoader s_Loader;
        static RenderTexture[] s_Eyes;
        static bool s_EyesPending, s_EyesDone;
        static int s_XRFrames; // head-camera renders into the XR display since the shot began
        const int SettleXRFrames = 10;
        static int s_EyesPendingFrame;
        static string s_EyeInfo;
        static Type s_MockApi;

        static void StartStereo(ShotSpec first)
        {
            var loaderType = Type.GetType("Unity.XR.MockHMD.MockHMDLoader, " + MockAssembly);
            s_MockApi = Type.GetType("Unity.XR.MockHMD.MockHMD, " + MockAssembly);
            var modeType = Type.GetType("Unity.XR.MockHMD.MockHMDBuildSettings+RenderMode, " + MockAssembly);
            if (loaderType == null || s_MockApi == null || modeType == null)
                throw new InvalidOperationException("com.unity.xr.mock-hmd is not installed in this project (run through tools/shot.sh --stereo)");

            s_Loader = (XRLoader)ScriptableObject.CreateInstance(loaderType);
            s_Loader.name = "Mock HMD (shot)";
            if (!s_Loader.Initialize()) throw new InvalidOperationException("Mock HMD loader did not initialise");
            if (!(bool)s_MockApi.GetMethod("SetRenderMode").Invoke(null, new[] { Enum.Parse(modeType, "SinglePassInstanced") }))
                throw new InvalidOperationException("MockHMD.SetRenderMode(SinglePassInstanced) returned false");
            SetEyeResolution(first);
            if (!s_Loader.Start()) throw new InvalidOperationException("Mock HMD loader did not start");
            RenderPipelineManager.endCameraRendering += OnEndCameraRendering;
            var display = s_Loader.GetLoadedSubsystem<XRDisplaySubsystem>();
            Debug.Log($"[Landfall] Shot stereo: loader={s_Loader.name} display running={display?.running} " +
                      $"XRSettings.enabled={XRSettings.enabled} device={XRSettings.loadedDeviceName}");
        }

        static void SetEyeResolution(ShotSpec spec)
        {
            if (!(bool)s_MockApi.GetMethod("SetEyeResolution").Invoke(null, new object[] { spec.width, spec.height }))
                throw new InvalidOperationException($"MockHMD.SetEyeResolution({spec.width}, {spec.height}) returned false");
        }

        static void BeginStereoShot(Camera camera, ShotSpec spec)
        {
            SetEyeResolution(spec);
            s_EyesPending = s_EyesDone = false;
            s_XRFrames = 0;
        }

        static void StopStereo()
        {
            RenderPipelineManager.endCameraRendering -= OnEndCameraRendering;
            ReleaseEyes();
            if (s_Loader == null) return;
            s_Loader.Stop();
            s_Loader.Deinitialize();
            UnityEngine.Object.DestroyImmediate(s_Loader);
            s_Loader = null;
        }

        static void ReleaseEyes()
        {
            if (s_Eyes == null) return;
            foreach (var rt in s_Eyes) if (rt != null) { rt.Release(); UnityEngine.Object.DestroyImmediate(rt); }
            s_Eyes = null;
        }

        // Requests a copy of the eye texture at the end of the head camera's next render; true once it is there.
        static bool StereoEyesReady()
        {
            if (s_EyesDone) return true;
            // The eye textures are (re)allocated when the display starts or the eye resolution changes; copy only
            // after the head camera has rendered into them for a few frames.
            if (!s_EyesPending && s_XRFrames < SettleXRFrames)
            {
                if (Time.frameCount - s_ShotStartFrame > 600) throw new InvalidOperationException($"only {s_XRFrames} XR frames rendered in 600 frames: {s_EyeInfo}");
                return false;
            }
            if (!s_EyesPending)
            {
                s_EyesPending = true;
                s_EyesPendingFrame = Time.frameCount;
                return false;
            }
            if (Time.frameCount - s_EyesPendingFrame > 30)
                throw new InvalidOperationException("the head camera did not render into the XR display within 30 frames: " + s_EyeInfo);
            return false;
        }

        static void OnEndCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            if (s_Loader == null || Bootstrap.Instance == null || camera != Bootstrap.Instance.Rig.HeadCamera) return;
            var display = s_Loader.GetLoadedSubsystem<XRDisplaySubsystem>();
            if (camera.stereoEnabled && display.GetRenderPassCount() > 0) s_XRFrames++;
            if (!s_EyesPending || s_EyesDone) return;
            var info = new List<string> { $"XRSettings.stereoRenderingMode={XRSettings.stereoRenderingMode}", $"camera.stereoEnabled={camera.stereoEnabled}" };
            var eyes = new List<(int pass, int param, int slice, RenderTargetIdentifier target)>();
            int passes = display.GetRenderPassCount();
            info.Add($"renderPasses={passes}");
            for (int p = 0; p < passes; p++)
            {
                display.GetRenderPass(p, out var pass);
                var d = pass.renderTargetDesc;
                int n = pass.GetRenderParameterCount();
                info.Add($"pass{p}: params={n} target={d.dimension} {d.width}x{d.height}x{d.volumeDepth} msaa={d.msaaSamples} {d.graphicsFormat}");
                for (int i = 0; i < n; i++)
                {
                    pass.GetRenderParameter(camera, i, out var rp);
                    float vfov = 2f * Mathf.Atan(1f / rp.projection.m11) * Mathf.Rad2Deg;
                    info.Add($"pass{p}/param{i}: slice={rp.textureArraySlice} occlusion-mesh-verts={(rp.occlusionMesh != null ? rp.occlusionMesh.vertexCount : 0)} vfov={vfov:F1} eye-x={rp.view.inverse.GetColumn(3).x:F4}");
                    eyes.Add((p, i, Mathf.Max(0, rp.textureArraySlice), pass.renderTarget));
                }
            }
            s_EyeInfo = string.Join("; ", info);
            // A render outside an XR frame (no render passes yet) is skipped; StereoEyesReady times out after 30 frames.
            if (eyes.Count != 2)
            {
                s_EyeInfo += " (expected 2 eyes)";
                return;
            }
            ReleaseEyes();
            display.GetRenderPass(eyes[0].pass, out var first);
            int w = first.renderTargetDesc.width, h = first.renderTargetDesc.height;
            s_Eyes = new RenderTexture[2];
            var cmd = new CommandBuffer { name = "Shot: copy XR eye slices" };
            for (int e = 0; e < 2; e++)
            {
                s_Eyes[e] = new RenderTexture(w, h, 0, GraphicsFormat.R8G8B8A8_SRGB) { name = "Shot eye " + e };
                s_Eyes[e].Create();
                cmd.Blit(eyes[e].target, s_Eyes[e], Vector2.one, Vector2.zero, eyes[e].slice, 0);
            }
            Graphics.ExecuteCommandBuffer(cmd);
            cmd.Release();
            s_EyesDone = true;
        }

        static void CaptureStereo(ShotSpec spec)
        {
            if (s_Eyes == null) throw new InvalidOperationException("no XR eye texture captured: " + s_EyeInfo);
            int w = s_Eyes[0].width, h = s_Eyes[0].height;
            var px = new Color32[2][];
            var previousActive = RenderTexture.active;
            for (int e = 0; e < 2; e++)
            {
                var tex = new Texture2D(w, h, TextureFormat.RGB24, false, false);
                RenderTexture.active = s_Eyes[e];
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                tex.Apply(false);
                px[e] = tex.GetPixels32();
                UnityEngine.Object.DestroyImmediate(tex);
            }
            RenderTexture.active = previousActive;
            ReleaseEyes();

            // URP renders into the XR eye texture top row first where the graphics API's UV origin is at the top
            // (Metal here); Texture2D rows are bottom-up, so flip those rows back to image orientation.
            bool flip = SystemInfo.graphicsUVStartsAtTop;
            var both = new Color32[2 * w * h];
            int differing = 0;
            long absDiff = 0;
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int src = (flip ? h - 1 - y : y) * w + x;
                var l = px[0][src];
                var r = px[1][src];
                both[y * 2 * w + x] = l;
                both[y * 2 * w + w + x] = r;
                int d = Math.Abs(l.r - r.r) + Math.Abs(l.g - r.g) + Math.Abs(l.b - r.b);
                absDiff += d;
                if (d > 12) differing++;
            }
            var sbs = new Texture2D(2 * w, h, TextureFormat.RGB24, false, false);
            sbs.SetPixels32(both);
            sbs.Apply(false);
            Directory.CreateDirectory(Path.GetDirectoryName(spec.path));
            File.WriteAllBytes(spec.path, sbs.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(sbs);

            var stats = Stats(both, 2 * w, h);
            var problems = new List<string>();
            if (PoseProblem(spec) is string poseProblem) problems.Add(poseProblem);
            foreach (var expected in SplitHooks(spec.hooks))
                if (!DebugHooks.TryGet(expected.Key, out _)) problems.Add($"DebugHooks lost '{expected.Key}'");
            if (stats.distinct < 2) problems.Add($"single flat colour ({stats.distinct} distinct colours)");
            if (stats.magenta > stats.total / 1000) problems.Add($"{stats.magenta} magenta pixels (error shader?)");
            if (stats.cyan > stats.total / 1000) problems.Add($"{stats.cyan} pure cyan pixels (shader-compiling placeholder?)");
            if (stats.black == stats.total) problems.Add("all black");
            if (differing == 0) problems.Add("left and right eyes are identical (no stereo parallax)");
            for (int e = 0; e < 2; e++)
                if (px[e].All(c => c.r < 4 && c.g < 4 && c.b < 4)) problems.Add((e == 0 ? "left" : "right") + " eye is all black");
            if (XRSettings.stereoRenderingMode != XRSettings.StereoRenderingMode.SinglePassInstanced)
                problems.Add($"stereo mode is {XRSettings.stereoRenderingMode}, not SinglePassInstanced");

            var bg = (Color32)Bootstrap.Instance.Rig.HeadCamera.backgroundColor;
            Result("SHOT", Group, spec.name, problems.Count == 0 ? "PASS" : "FAIL", spec.path,
                $"stereo {w}x{h} per eye; L/R differ (>12 summed RGB) in {differing} px ({100.0 * differing / (w * h):F2}%), mean |L-R|={absDiff / (double)(w * h):F2}; " +
                $"distinct={stats.distinct} magenta={stats.magenta} cyan={stats.cyan} top-centre=({stats.top.r},{stats.top.g},{stats.top.b}) " +
                $"clear-srgb8=({bg.r},{bg.g},{bg.b}); {s_EyeInfo}" + (problems.Count > 0 ? " problems: " + string.Join("; ", problems) : ""));
            var hooks = string.Join(";", DebugHooks.All.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).Select(kv => kv.Key + "=" + kv.Value));
            Debug.Log($"[Landfall] Shot {spec.name} (stereo): DebugHooks.All = {{{hooks}}}");
            Result("HOOKS", Group, spec.name, hooks);
            if (problems.Count > 0) UnityEditor.SessionState.SetBool(FailedKey, true);
        }
    }
}
