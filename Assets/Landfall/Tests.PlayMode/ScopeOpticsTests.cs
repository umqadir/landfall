using System;
using System.Collections;
using System.Collections.Generic;
using Landfall.App;
using Landfall.Core;
using Landfall.Sky;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Landfall.PlayModeTests
{
    /// <summary>
    /// Optical bench for the sextant scope: Gaussian test markers on the sky layer at known world directions, the
    /// scope texture read back, centroids compared with the tangent projection of a 7 degree field on 1024 px.
    /// Pixel coordinates: x right, y up from the bottom row, pixel centres at i + 0.5, image centre (512, 512).
    /// </summary>
    public sealed class ScopeOpticsTests : MainSceneFixture
    {
        const int N = ScopeOptics.Resolution;
        const double MarkerDistance = 1000.0;
        const float SigmaPx = 1.6f;
        const double CentroidTolPx = 0.2;

        // Angular spot on the sky layer: colour x exp(-|v - dir|^2 / 2 sigma^2) x _SkyCam.x (the per-camera path gain),
        // v the per-pixel view direction from the camera, so the spot is centred exactly on _Dir.
        const string MarkerShaderSource = @"
Shader ""Hidden/LandfallTest/ScopeMarker""
{
    Properties { _Dir (""Dir"", Vector) = (0,0,1,0) _Sigma (""Sigma"", Float) = 0.0002 _Color (""Color"", Color) = (1,1,1,1) }
    SubShader
    {
        Tags { ""RenderPipeline"" = ""UniversalPipeline"" ""Queue"" = ""Geometry"" }
        Pass
        {
            Tags { ""LightMode"" = ""SRPDefaultUnlit"" }
            ZWrite Off ZTest Always Cull Off Blend One One
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include ""Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl""
            float4 _Dir; float _Sigma; float4 _Color; float4 _SkyCam;
            struct A { float4 positionOS : POSITION; };
            struct V { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; };
            V Vert(A i) { V o; o.positionWS = TransformObjectToWorld(i.positionOS.xyz); o.positionCS = TransformWorldToHClip(o.positionWS); return o; }
            half4 Frag(V i) : SV_Target
            {
                float3 d = normalize(i.positionWS - _WorldSpaceCameraPos) - _Dir.xyz;
                float g = exp(-dot(d, d) / (2.0 * _Sigma * _Sigma));
                return half4(_Color.rgb * g * _SkyCam.x, 1.0);
            }
            ENDHLSL
        }
    }
}";

        static readonly double PxPerTan = 0.5 * N / Math.Tan(3.5 * Math.PI / 180.0);
        static readonly float[] s_SrgbToLinear = BuildDecode();

        static int s_ManualRenders;
        readonly List<Object> m_Owned = new List<Object>();
        Shader m_MarkerShader;
        Texture2D m_Readback;
        float[] m_Pixels;
        bool m_AsyncCompile;

        ScopeOptics Scope => (ScopeOptics)Bootstrap.Instance.Sky.Scope;

        [TearDown]
        public void DestroyOwned()
        {
            foreach (var o in m_Owned) if (o != null) Object.Destroy(o);
            m_Owned.Clear();
#if UNITY_EDITOR
            UnityEditor.ShaderUtil.allowAsyncCompilation = m_AsyncCompile;
#endif
        }

        // ---------------------------------------------------------------- tests

        [UnityTest]
        public IEnumerator Direct_IsUprightTangentProjection()
        {
            Setup();
            Basis(40, 5, 0, out var r, out var u, out var f);
            Pose(r, u, f);
            Scope.SetAngle(35); // reflected path looks well away
            Scope.SetShades(0, 0);
            Marker(f);
            Marker(Rot(f, r, 2.0));
            Marker(Rot(f, u, 1.5));
            yield return Capture();

            AssertCentroid(512, 512, "line of sight");
            AssertCentroid(512 + PxPerTan * Math.Tan(Rad(2.0)), 512, "2 deg toward telescope +X lands right");
            AssertCentroid(512, 512 + PxPerTan * Math.Tan(Rad(1.5)), "1.5 deg toward telescope +Y lands above");
        }

        [UnityTest]
        public IEnumerator Reflected_CentresBodyAtItsAltitude_AndLargerAngleLowersIt()
        {
            Setup();
            Basis(200, 0, 0, out var r, out var u, out var f);
            Pose(r, u, f);
            Scope.SetShades(0, 0);
            Marker(AltAz(35, 200));

            Scope.SetAngle(35);
            yield return Capture();
            AssertCentroid(512, 512, "angle 35, body at 35");

            Scope.SetAngle(35.1);
            yield return Capture();
            double y = 512 + PxPerTan * Math.Tan(Rad(-0.1));
            AssertCentroid(512, y, $"angle 35.1 lowers the body by {512 - y:F2} px");
        }

        [UnityTest]
        public IEnumerator Roll_SwingsReflectedBodyThroughAnArc()
        {
            Setup();
            const double angle = 35, rollDeg = 3;
            Scope.SetShades(0, 0);
            Scope.SetAngle(angle);
            var m = AltAz(35, 120);
            Marker(m);

            var x = new double[3];
            var y = new double[3];
            for (int k = 0; k < 3; k++)
            {
                double roll = (k - 1) * rollDeg;
                Basis(120, 0, roll, out var r, out var u, out var f);
                Pose(r, u, f);
                yield return Capture();
                // Independent expectation: the reflected view shows source R d at view direction d, with R the
                // rotation turning f toward u by the angle, so the body appears at d = R^-1 m.
                var n = Vec3d.Cross(f, u).Normalized;
                var d = Rodrigues(m, n, -angle);
                double ex = 512 + PxPerTan * Vec3d.Dot(d, r) / Vec3d.Dot(d, f);
                double ey = 512 + PxPerTan * Vec3d.Dot(d, u) / Vec3d.Dot(d, f);
                AssertCentroid(ex, ey, $"roll {roll}", out x[k], out y[k]);
            }
            Assert.That(x[0] - 512, Is.EqualTo(-(x[2] - 512)).Within(0.3), "sideways swing is symmetric");
            Assert.That(Math.Abs(x[2] - 512), Is.GreaterThan(100), "the body moves sideways with roll");
            Assert.That(y[1], Is.GreaterThan(y[0] + 1).And.GreaterThan(y[2] + 1), "image row is extreme at roll 0");
            // Against the (level) horizon through the centre the body is lowest at roll 0, as on a real sextant.
            for (int k = 0; k < 3; k += 2)
            {
                double roll = Rad((k - 1) * rollDeg);
                double h = (y[k] - 512) * Math.Cos(roll) - (x[k] - 512) * Math.Sin(roll);
                Assert.That(h, Is.GreaterThan(y[1] - 512 + 1), $"height above the horizon at roll {(k - 1) * rollDeg}");
            }
        }

        [UnityTest]
        public IEnumerator Shades_ReachEachCameraOnTheGpu_AndPathsAddAsLight()
        {
            Setup();
            var root = Bootstrap.Instance.Sky;
            Assert.That(Rig.HeadCamera.cullingMask & SkyLayout.LayerMask, Is.Not.Zero, "head camera renders the sky layer");
            Assert.That(Scope.DirectCamera.cullingMask, Is.EqualTo(SkyLayout.LayerMask), "scope cameras render only the sky layer");

            // Same frame, two cameras, different _SkyCam: direct (horizon shade 1, density 0.6) and reflected
            // (index shade 1, density 1.0). If the global did not take effect per camera both would show one gain.
            Basis(300, 0, 0, out var r, out var u, out var f);
            Pose(r, u, f);
            Scope.SetAngle(35);
            // The reflected view's axes: f and u turned toward u by the angle. Direct marker 1.5 deg right of centre,
            // reflected marker 1.5 deg left.
            var rf = Rot(f, u, 35);
            var ru = Rot(u, f, -35);
            double side = PxPerTan * Math.Tan(Rad(1.5));
            Marker(Dir(r, u, f, 1.5, 0));
            Marker(Dir(r, ru, rf, -1.5, 0));
            Scope.SetShades(0, 0);
            yield return Capture();
            double direct0 = Flux(512 + side, 512), reflected0 = Flux(512 - side, 512);
            Assert.That(direct0, Is.GreaterThan(1.0), "direct marker visible");
            Assert.That(reflected0, Is.GreaterThan(1.0), "reflected marker visible");

            var seen = new Dictionary<Camera, Vector4>();
            int camId = Shader.PropertyToID("_SkyCam");
            void OnEnd(ScriptableRenderContext c, Camera cam) => seen[cam] = Shader.GetGlobalVector(camId);
            RenderPipelineManager.endCameraRendering += OnEnd;
            try
            {
                Scope.SetShades(1, 1);
                yield return Capture();
                RenderHeadOnce();
            }
            finally { RenderPipelineManager.endCameraRendering -= OnEnd; }
            double direct1 = Flux(512 + side, 512), reflected1 = Flux(512 - side, 512);

            TestContext.WriteLine($"shade 1/1 vs 0/0 flux ratios: direct {direct1 / direct0:F4} (expect {Math.Pow(10, -0.6):F4}), reflected {reflected1 / reflected0:F4} (expect 0.1000); render path: {(s_ManualRenders > 0 ? "manual Camera.Render" : "player loop")}");
            Assert.That(direct1 / direct0, Is.EqualTo(Math.Pow(10, -0.6)).Within(0.03 * Math.Pow(10, -0.6)), "horizon shade 1 on the direct path");
            Assert.That(reflected1 / reflected0, Is.EqualTo(0.1).Within(0.003), "index shade 1 on the reflected path");
            Assert.That(seen.ContainsKey(Scope.DirectCamera) && seen.ContainsKey(Scope.ReflectedCamera) && seen.ContainsKey(Rig.HeadCamera), Is.True, "all three cameras rendered");
            AssertCam(seen[Scope.DirectCamera], 0.5f * Mathf.Pow(10, -0.6f), -2f + 2.5f * 0.6f, 1f, "direct");
            AssertCam(seen[Scope.ReflectedCamera], 0.5f * 0.1f, -2f + 2.5f, 1f, "reflected");
            AssertCam(seen[Rig.HeadCamera], 1f, 0f, 0f, "head (naked eye)");

            // Angle 0: both paths see the same marker at the same pixels; the composite must be 1 - (1 - a)(1 - b).
            Marker(f);
            Scope.SetAngle(0);
            Scope.SetShades(4, 0);
            yield return Capture();
            var a = Window(512, 512, 6);
            Scope.SetShades(0, 3);
            yield return Capture();
            var b = Window(512, 512, 6);
            Scope.SetShades(0, 0);
            yield return Capture();
            var c = Window(512, 512, 6);
            double worst = 0, peak = 0;
            for (int i = 0; i < c.Length; i++)
            {
                worst = Math.Max(worst, Math.Abs(c[i] - (1 - (1 - a[i]) * (1 - b[i]))));
                peak = Math.Max(peak, c[i]);
            }
            Assert.That(peak, Is.GreaterThan(0.6), "both paths add (one alone peaks near 0.5)");
            TestContext.WriteLine($"composite: peak {peak:F3}, worst |c - (1 - (1 - a)(1 - b))| {worst:F4}");
            Assert.That(worst, Is.LessThan(0.012), "composite = 1 - (1 - direct)(1 - reflected)");
            yield return null;
        }

        [UnityTest]
        public IEnumerator FieldStop_IsBlackOutsideTheInscribedCircle()
        {
            Setup();
            Basis(0, 0, 0, out var r, out var u, out var f);
            Pose(r, u, f);
            Scope.SetAngle(0);
            Scope.SetShades(0, 0);
            // A marker just inside the corner of the square (outside the circle) and one just inside the circle's edge.
            Marker(Dir(r, u, f, 3.3, 3.3));
            Marker(Dir(r, u, f, 0, 3.3));
            yield return Capture();
            Assert.That(Flux(512 + PxPerTan * Math.Tan(Rad(3.3)), 512 + PxPerTan * Math.Tan(Rad(3.3))), Is.LessThan(1e-3), "corner is black");
            Assert.That(Flux(512, 512 + PxPerTan * Math.Tan(Rad(3.3))), Is.GreaterThan(1.0), "inside the stop is visible");
        }

        // ---------------------------------------------------------------- setup and capture

        void Setup()
        {
#if UNITY_EDITOR
            m_AsyncCompile = UnityEditor.ShaderUtil.allowAsyncCompilation;
            UnityEditor.ShaderUtil.allowAsyncCompilation = false;
            m_MarkerShader = UnityEditor.ShaderUtil.CreateShaderAsset(MarkerShaderSource, true);
            Assert.That(UnityEditor.ShaderUtil.ShaderHasError(m_MarkerShader), Is.False, "test marker shader compiles");
            m_Owned.Add(m_MarkerShader);
#else
            Assert.Ignore("The test marker shader is compiled with UnityEditor.ShaderUtil.");
#endif
            Assert.That(Scope, Is.Not.Null);
            // The markers are the only light on the bench: the sky's own renderers (background, Sun and Moon, stars,
            // planets) are switched off for this scene load, or a daylight sky floods every centroid window.
            foreach (var r in Bootstrap.Instance.Sky.GetComponentsInChildren<Renderer>())
                if (r.gameObject.layer == SkyLayout.Layer) r.gameObject.SetActive(false);
            Scope.SetActive(true);
            m_Readback = new Texture2D(N, N, TextureFormat.RGBA32, false, false);
            m_Owned.Add(m_Readback);
            m_Pixels = new float[N * N];
        }

        void Pose(Vec3d r, Vec3d u, Vec3d f) =>
            Scope.SetPose(Rig.Head.position, Quaternion.LookRotation(V(f), V(u)));

        void Marker(Vec3d dir)
        {
            var mat = new Material(m_MarkerShader);
            mat.SetVector("_Dir", new Vector4((float)dir.X, (float)dir.Y, (float)dir.Z, 0f));
            mat.SetFloat("_Sigma", (float)(SigmaPx / PxPerTan));
            m_Owned.Add(mat);
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            Object.Destroy(go.GetComponent<Collider>());
            go.layer = SkyLayout.Layer;
            go.name = "Scope test marker";
            go.transform.SetPositionAndRotation(Rig.Head.position + V(dir) * (float)MarkerDistance, Quaternion.LookRotation(V(dir)));
            go.transform.localScale = Vector3.one * (float)(2 * MarkerDistance * Math.Tan(Rad(0.25)));
            go.GetComponent<Renderer>().sharedMaterial = mat;
            m_Owned.Add(go);
        }

        // Waits for two fresh composites (the player loop renders the scope cameras; if this editor renders no frames
        // of its own, they are rendered by hand), then reads the scope texture back as linear red values.
        IEnumerator Capture()
        {
            int start = Scope.CompositeCount;
            for (int frames = 0; Scope.CompositeCount < start + 2; frames++)
            {
                yield return null;
                if (frames >= 3 && Scope.CompositeCount < start + 2)
                {
                    s_ManualRenders++;
                    Scope.DirectCamera.Render();
                    Scope.ReflectedCamera.Render();
                }
                Assert.That(frames, Is.LessThan(60), "scope composites");
            }
            var prev = RenderTexture.active;
            RenderTexture.active = (RenderTexture)Scope.Texture;
            m_Readback.ReadPixels(new Rect(0, 0, N, N), 0, 0, false);
            m_Readback.Apply(false);
            RenderTexture.active = prev;
            var px = m_Readback.GetPixels32();
            for (int i = 0; i < px.Length; i++) m_Pixels[i] = s_SrgbToLinear[px[i].r];
        }

        void RenderHeadOnce()
        {
            var cam = Rig.HeadCamera;
            var rt = new RenderTexture(64, 64, 24) { name = "Scope test head" };
            var prev = cam.targetTexture;
            cam.targetTexture = rt;
            cam.Render();
            cam.targetTexture = prev;
            rt.Release();
            Object.Destroy(rt);
        }

        // ---------------------------------------------------------------- image measures

        const int Half = 12;

        void AssertCentroid(double ex, double ey, string what) => AssertCentroid(ex, ey, what, out _, out _);

        void AssertCentroid(double ex, double ey, string what, out double cx, out double cy)
        {
            Centroid(ex, ey, out cx, out cy, out double flux);
            Brightest(out int bx, out int by);
            Assert.That(flux, Is.GreaterThan(1.0), $"{what}: no marker near ({ex:F2}, {ey:F2}); brightest pixel ({bx}, {by})");
            Assert.That(cx, Is.EqualTo(ex).Within(CentroidTolPx), $"{what}: centroid x ({cx:F3}, {cy:F3}) vs ({ex:F3}, {ey:F3})");
            Assert.That(cy, Is.EqualTo(ey).Within(CentroidTolPx), $"{what}: centroid y ({cx:F3}, {cy:F3}) vs ({ex:F3}, {ey:F3})");
            TestContext.WriteLine($"{what}: centroid ({cx:F3}, {cy:F3}) expected ({ex:F3}, {ey:F3}) flux {flux:F2}");
        }

        void Centroid(double ex, double ey, out double cx, out double cy, out double flux)
        {
            int x0 = (int)Math.Floor(ex) - Half, y0 = (int)Math.Floor(ey) - Half;
            double sx = 0, sy = 0, s = 0;
            for (int y = Math.Max(0, y0); y <= Math.Min(N - 1, y0 + 2 * Half); y++)
            for (int x = Math.Max(0, x0); x <= Math.Min(N - 1, x0 + 2 * Half); x++)
            {
                double v = m_Pixels[y * N + x];
                sx += v * (x + 0.5); sy += v * (y + 0.5); s += v;
            }
            flux = s;
            cx = s > 0 ? sx / s : double.NaN;
            cy = s > 0 ? sy / s : double.NaN;
        }

        double Flux(double ex, double ey)
        {
            Centroid(ex, ey, out _, out _, out double flux);
            return flux;
        }

        float[] Window(int cx, int cy, int half)
        {
            var w = new float[(2 * half) * (2 * half)];
            int k = 0;
            for (int y = cy - half; y < cy + half; y++)
            for (int x = cx - half; x < cx + half; x++)
                w[k++] = m_Pixels[y * N + x];
            return w;
        }

        void Brightest(out int bx, out int by)
        {
            int best = 0;
            for (int i = 1; i < m_Pixels.Length; i++) if (m_Pixels[i] > m_Pixels[best]) best = i;
            bx = best % N; by = best / N;
        }

        static void AssertCam(Vector4 v, float gain, float magOffset, float isScope, string what)
        {
            Assert.That(v.x, Is.EqualTo(gain).Within(1e-6f), what + " PathGain");
            Assert.That(v.y, Is.EqualTo(magOffset).Within(1e-5f), what + " StarMagOffset");
            Assert.That(v.z, Is.EqualTo(isScope), what + " IsScope");
            Assert.That(v.w, Is.EqualTo(2.2f).Within(1e-6f), what + " MinStarFootprintPx");
        }

        // ---------------------------------------------------------------- geometry (independent of ScopeMath)

        // Telescope axes: yaw clockwise from north (+Z) to east (+X), pitch up, roll turning up toward right.
        static void Basis(double yaw, double pitch, double roll, out Vec3d r, out Vec3d u, out Vec3d f)
        {
            f = AltAz(pitch, yaw);
            var r0 = new Vec3d(Math.Cos(Rad(yaw)), 0, -Math.Sin(Rad(yaw)));
            var u0 = Vec3d.Cross(f, r0); // left-handed: up = forward x right
            u = u0 * Math.Cos(Rad(roll)) + r0 * Math.Sin(Rad(roll));
            r = r0 * Math.Cos(Rad(roll)) - u0 * Math.Sin(Rad(roll));
        }

        // World direction: (sin Az cos Alt, sin Alt, cos Az cos Alt).
        static Vec3d AltAz(double alt, double az) =>
            new Vec3d(Math.Sin(Rad(az)) * Math.Cos(Rad(alt)), Math.Sin(Rad(alt)), Math.Cos(Rad(az)) * Math.Cos(Rad(alt)));

        // f turned toward the unit vector t (perpendicular to f) by deg.
        static Vec3d Rot(Vec3d f, Vec3d t, double deg) => f * Math.Cos(Rad(deg)) + t * Math.Sin(Rad(deg));

        // The direction whose tangent-plane offsets from f are (tan xDeg, tan yDeg) along r and u.
        static Vec3d Dir(Vec3d r, Vec3d u, Vec3d f, double xDeg, double yDeg) =>
            (f + r * Math.Tan(Rad(xDeg)) + u * Math.Tan(Rad(yDeg))).Normalized;

        static Vec3d Rodrigues(Vec3d v, Vec3d n, double deg)
        {
            double c = Math.Cos(Rad(deg)), s = Math.Sin(Rad(deg));
            return v * c + Vec3d.Cross(n, v) * s + n * (Vec3d.Dot(n, v) * (1 - c));
        }

        static double Rad(double deg) => deg * Math.PI / 180.0;
        static Vector3 V(Vec3d v) => new Vector3((float)v.X, (float)v.Y, (float)v.Z);

        static float[] BuildDecode()
        {
            var t = new float[256];
            for (int i = 0; i < 256; i++) t[i] = Mathf.GammaToLinearSpace(i / 255f);
            return t;
        }
    }
}
