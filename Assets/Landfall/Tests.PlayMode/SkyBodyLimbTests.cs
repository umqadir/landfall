using System;
using System.Collections;
using System.Globalization;
using Landfall.Common;
using Landfall.Core;
using Landfall.Sky;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Landfall.PlayModeTests
{
    /// <summary>
    /// Renders the Sun through a narrow sky-only camera and finds its upper and lower limbs from the pixels. Each must
    /// sit at Core's apparent altitude of the true limb (centre -/+ SD), which holds only if every limb point is
    /// refracted on its own: near the horizon the disc comes out flattened by the difference.
    /// </summary>
    public sealed class SkyBodyLimbTests : MainSceneFixture
    {
        const int Size = 1025;              // odd: the middle column is the optical axis
        const float FieldDeg = 1f;          // 3.5" per pixel
        const double ToleranceArcmin = 0.05;

        [UnityTest]
        public IEnumerator SunLimbs_MatchCoreRefractionOfEachLimb()
        {
            var sky = SkyRoot.Instance;
            Assert.That(sky, Is.Not.Null);
            Assert.That(sky.World.RefractionScale, Is.EqualTo(1.0), "standard refraction expected");
            // Saturating exposure: the disc is flat white inside the limb, so a pixel's value is its limb coverage.
            DebugHooks.Set("sky.exposure", "1e-3");
            DebugHooks.Set("sky.sunaz", "200");
            // The disc alone: the background's sky and the eye's glare around the Sun would saturate with it.
            sky.transform.Find("Sky Background").gameObject.SetActive(false);

            var rt = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGBFloat) { antiAliasing = 1, name = "Limb test" };
            rt.Create();
            var tex = new Texture2D(Size, Size, TextureFormat.RGBAFloat, false, true);
            var go = new GameObject("Limb test camera");
            var cam = go.AddComponent<Camera>();
            cam.enabled = false;
            cam.cullingMask = SkyLayout.LayerMask;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.fieldOfView = FieldDeg;
            cam.aspect = 1f;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 5000f;
            cam.allowMSAA = false;
            cam.allowHDR = false;
            cam.targetTexture = rt;

            double worst = 0.0;
            try
            {
                foreach (double trueAlt in new[] { 0.0, 45.0 })
                {
                    DebugHooks.Set("sky.sunalt", trueAlt.ToString("R", CultureInfo.InvariantCulture));
                    yield return null;
                    yield return null;

                    BodyInput sun = sky.Inputs.Sun;
                    Assert.That(sun.Present, Is.True);
                    Vector3 v = sun.DirTrue;
                    double altC = Math.Atan2(v.y, Math.Sqrt((double)v.x * v.x + (double)v.z * v.z)) * Angles.RadToDeg;
                    double az = Math.Atan2(v.x, v.z) * Angles.RadToDeg;
                    double sdDeg = sun.SdRad * Angles.RadToDeg;
                    var w = sky.World;
                    double lowerExpected = Corrections.ApparentFromTrueAltitude(altC - sdDeg, w.TemperatureC, w.PressureHpa);
                    double upperExpected = Corrections.ApparentFromTrueAltitude(altC + sdDeg, w.TemperatureC, w.PressureHpa);
                    double pitch = 0.5 * (lowerExpected + upperExpected);

                    go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.Euler((float)-pitch, (float)az, 0f));
                    cam.Render();
                    var prev = RenderTexture.active;
                    RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0, 0, Size, Size), 0, 0, false);
                    tex.Apply(false);
                    RenderTexture.active = prev;
                    Color[] px = tex.GetPixels();

                    // Mean over the three middle columns (the limb's curvature over one pixel is 0.03").
                    double lowerRow = 0, upperRow = 0;
                    for (int col = Size / 2 - 1; col <= Size / 2 + 1; col++)
                    {
                        lowerRow += LimbRow(px, col, -1) / 3.0;
                        upperRow += LimbRow(px, col, +1) / 3.0;
                    }
                    double lower = RowAltitude(lowerRow, pitch), upper = RowAltitude(upperRow, pitch);
                    double errLower = (lower - lowerExpected) * 60.0, errUpper = (upper - upperExpected) * 60.0;
                    Debug.Log($"[Landfall] Sun limb test, true centre {altC:F4} deg: lower limb apparent {lower:F5} (Core {lowerExpected:F5}), " +
                              $"error {errLower:+0.0000;-0.0000}'; upper {upper:F5} (Core {upperExpected:F5}), error {errUpper:+0.0000;-0.0000}'; " +
                              $"vertical diameter {(upper - lower) * 60.0:F3}' vs true {2.0 * sdDeg * 60.0:F3}'");
                    Assert.That(Math.Abs(errLower), Is.LessThan(ToleranceArcmin), $"lower limb at true alt {trueAlt}");
                    Assert.That(Math.Abs(errUpper), Is.LessThan(ToleranceArcmin), $"upper limb at true alt {trueAlt}");
                    worst = Math.Max(worst, Math.Max(Math.Abs(errLower), Math.Abs(errUpper)));
                }
                Debug.Log($"[Landfall] Sun limb test: worst error {worst:F4}' (tolerance {ToleranceArcmin}')");
            }
            finally
            {
                cam.targetTexture = null;
                UnityEngine.Object.Destroy(go);
                UnityEngine.Object.Destroy(tex);
                rt.Release();
                UnityEngine.Object.Destroy(rt);
            }
        }

        /// <summary>
        /// Continuous row coordinate (pixel units from the bottom edge) of the limb along one column, going from the
        /// middle row in direction <paramref name="dir"/>. The shader ramps coverage linearly over one pixel centred on
        /// the limb, so the 50% point is exactly the sum of the edge pixels' values relative to a fully covered pixel
        /// a few rows inside.
        /// </summary>
        static double LimbRow(Color[] px, int col, int dir)
        {
            int row = Size / 2;
            float inside = px[row * Size + col].r;
            Assert.That(inside, Is.GreaterThan(0.5f), "disc centre is not lit");
            while (row > 0 && row < Size - 1 && px[(row + dir) * Size + col].r > 0.5f * inside) row += dir;
            int k = row - 4 * dir;                  // fully covered reference pixel
            double reference = px[k * Size + col].r;
            double sum = 0;
            for (int j = k + dir; j >= 0 && j < Size && Math.Abs(j - k) <= 12; j += dir) sum += px[j * Size + col].r / reference;
            return dir > 0 ? k + 1 + sum : k - sum;
        }

        static double RowAltitude(double y, double pitch)
        {
            double ty = (y / Size * 2.0 - 1.0) * Math.Tan(0.5 * FieldDeg * Angles.DegToRad);
            return pitch + Math.Atan(ty) * Angles.RadToDeg;
        }
    }
}
