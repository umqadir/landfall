using System.Collections;
using Landfall.Common;
using Landfall.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Landfall.PlayModeTests
{
    /// <summary>
    /// The rendered sea horizon sits at Core's dip for the height of eye, to a fraction of a pixel: a level camera
    /// with a 2 deg vertical field (about 7 arcsec per pixel) renders the sky layer into a float target. The edge is
    /// box coverage over exactly one row, so it sits at that row plus the row's sea fraction, measured against sky and
    /// sea luminance extrapolated into the row from its neighbours on each side. The sea is not flat there: aerial
    /// perspective brightens it toward the horizon sky as the distance to the water grows without bound at the edge,
    /// so a fixed sea reference a few rows below reads the edge low, the more so the farther the horizon.
    /// </summary>
    public sealed class SkyHorizonTests : MainSceneFixture
    {
        const int SkyLayer = 28;           // Landfall.Sky.SkyLayout.Layer
        const int Width = 32, Height = 1024;
        const float FovDeg = 2f;
        const int Frames = 8;   // averaged: the dither changes every frame
        const int Span = 8;     // profile rows each side of the expected edge

        [UnityTest]
        public IEnumerator Horizon_SitsAtCoreDip_ForTwoEyeHeights()
        {
            // Daylight, horizon fully distinct, low exposure so the tone curve is linear (fractions stay exact).
            DebugHooks.Set("sky.sunalt", "30");
            DebugHooks.Set("sky.sunaz", "180");
            DebugHooks.Set("sky.contrast", "1");
            DebugHooks.Set("sky.exposure", "2e-5");

            var go = new GameObject("Horizon test camera");
            var cam = go.AddComponent<Camera>();
            cam.cullingMask = 1 << SkyLayer;
            cam.fieldOfView = FovDeg;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 1000f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.allowMSAA = false;
            go.transform.SetPositionAndRotation(new Vector3(0f, 1.6f, 0f), Quaternion.identity);   // level, looking north
            var rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            cam.targetTexture = rt;
            var tex = new Texture2D(Width, Height, TextureFormat.RGBAFloat, false, true);

            try
            {
                foreach (double eye in new[] { 2.5, 24.0 })
                {
                    DebugHooks.Set(World.KeyEye, eye.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    yield return WaitFrames(4);

                    double dipRad = Corrections.DipArcmin(eye) / 60.0 * Angles.DegToRad;
                    double expected = Height * 0.5 * (1.0 - System.Math.Tan(dipRad) / System.Math.Tan(FovDeg * 0.5 * Angles.DegToRad)); // from the bottom edge
                    int e = (int)System.Math.Floor(expected);

                    // Luminance of rows e - Span .. e + Span, averaged over the columns (the horizon is level) and frames.
                    var profile = new double[2 * Span + 1];
                    for (int f = 0; f < Frames; f++)
                    {
                        yield return null;
                        RenderTexture.active = rt;
                        tex.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
                        tex.Apply();
                        RenderTexture.active = null;
                        var px = tex.GetPixels();
                        for (int j = 0; j < profile.Length; j++)
                        for (int x = 0; x < Width; x++)
                            profile[j] += Luma(px[(e - Span + j) * Width + x]) / (Width * Frames);
                    }
                    double L(int y) => profile[y - e + Span];

                    // The partly covered row spans the whole sky/sea step between its neighbours.
                    int k = e;
                    for (int y = e - 2; y <= e + 2; y++)
                        if (L(y + 1) - L(y - 1) > L(k + 1) - L(k - 1)) k = y;
                    double sky = L(k + 1) + 0.5 * L(k + 2) - 0.5 * L(k + 4);   // least-squares line through rows k+1..k+4, at k
                    double sea = 3.0 * L(k - 1) - 3.0 * L(k - 2) + L(k - 3);   // parabola through rows k-3..k-1, at k
                    Assert.That(sky - sea, Is.GreaterThan(0.05 * sky), $"eye {eye} m: no sky/sea contrast at the horizon (sky {sky}, sea {sea})");
                    double measured = k + (sky - L(k)) / (sky - sea);
                    TestContext.WriteLine($"eye {eye} m: dip {Corrections.DipArcmin(eye):F3}' horizon row {measured:F3} expected {expected:F3} (error {measured - expected:+0.000;-0.000} px, {(measured - expected) * FovDeg * 3600.0 / Height:F2} arcsec)");
                    Assert.That(measured, Is.EqualTo(expected).Within(0.25), $"eye {eye} m: horizon row");
                }
            }
            finally
            {
                foreach (var k in new[] { World.KeyEye, "sky.sunalt", "sky.sunaz", "sky.contrast", "sky.exposure" }) DebugHooks.Set(k, null);
                cam.targetTexture = null;
                Object.Destroy(go);
                Object.Destroy(rt);
                Object.Destroy(tex);
            }
        }

        static float Luma(Color c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;
    }
}
