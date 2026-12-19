using System;
using System.Globalization;
using Landfall.Common;
using Landfall.Core;
using NUnit.Framework;
using UnityEngine;
using CoreSky = Landfall.Core.Sky;

namespace Landfall.Sky.Tests
{
    /// <summary>
    /// The star shader's refraction against Core. SkyRefraction is the float
    /// port of Shaders/Sky/SkyRefraction.hlsl and SkyCommon.hlsl's SkyApparentDir; this runs the same path as
    /// Stars.shader's vertex program (float unit vector at a true altitude and azimuth, ApparentDir) and reads the
    /// result's altitude back in double. Core's formula is not used here, only Corrections.ApparentFromTrueAltitude.
    /// The real-sky cases run the whole star path (World.Stars directions, World's equator-to-world matrix through
    /// WorldSkySource, the shader's refraction) against Core.Sky.Star for every navigational star above the horizon.
    /// </summary>
    public sealed class SkyAgreementTests
    {
        const double ToleranceArcmin = 0.02;
        const double HeightOfEyeM = 4.0;
        static readonly double[] AzimuthsDeg = { 0.0, 37.0, 90.0, 133.3, 180.0, 226.0, 270.0, 311.7 };

        [TestCase(10.0, 1010.0, TestName = "Standard_10C_1010hPa")]
        [TestCase(-25.0, 1045.0, TestName = "ColdHighPressure_m25C_1045hPa")]
        [TestCase(10.0, 0.0, TestName = "NoAir_f0")]
        public void ShaderApparentAltitude_MatchesCore(double tempC, double pressureHpa)
        {
            float f = (float)Corrections.RefractionFactor(tempC, pressureHpa);
            double horizonDeg = -Corrections.DipArcmin(HeightOfEyeM) / 60.0;
            double worst = 0.0, worstTrue = double.NaN, worstAz = double.NaN, worstApp = double.NaN;
            int samples = 0;

            foreach (double t in TrueAltitudes())
            {
                double core = Corrections.ApparentFromTrueAltitude(t, tempC, pressureHpa);
                if (core <= horizonDeg) continue;
                foreach (double az in AzimuthsDeg)
                {
                    double ca = Math.Cos(t * Math.PI / 180.0);
                    var dir = new Vector3((float)(Math.Sin(az * Math.PI / 180.0) * ca), (float)Math.Sin(t * Math.PI / 180.0),
                                          (float)(Math.Cos(az * Math.PI / 180.0) * ca));
                    Vector3 app = SkyRefraction.ApparentDir(dir, f);
                    double alt = Math.Atan2(app.y, Math.Sqrt((double)app.x * app.x + (double)app.z * app.z)) * 180.0 / Math.PI;
                    double err = Math.Abs(alt - core) * 60.0;
                    samples++;
                    if (err > worst) { worst = err; worstTrue = t; worstAz = az; worstApp = core; }
                }
            }

            TestContext.WriteLine($"f = {f:F5}, horizon {horizonDeg * 60.0:F2}' ({HeightOfEyeM} m): {samples} samples, " +
                                  $"worst |shader - Core| = {worst:F5}' at true {worstTrue:F3} deg (apparent {worstApp:F4} deg), azimuth {worstAz} deg");
            Assert.That(samples, Is.GreaterThan(50000));
            Assert.That(worst, Is.LessThan(ToleranceArcmin),
                $"worst {worst:F5}' at true altitude {worstTrue} deg, azimuth {worstAz} deg");
        }

        // UTC times found with Core (Sky.Twilight of the Sun's true altitude) for 40 N, 40 W on 2026-11-23:
        // nautical twilight 19:48-20:22, night from 20:54.
        [TestCase("2026-11-23T20:05:00Z", TwilightPhase.Nautical, TestName = "RealSky_NauticalTwilight_40N_40W")]
        [TestCase("2026-11-23T23:00:00Z", TwilightPhase.Night, TestName = "RealSky_Night_40N_40W")]
        public void RenderedNavStarAltitudes_MatchCoreSkyStar(string utcIso, TwilightPhase phase)
        {
            const double lat = 40.0, lon = -40.0;
            DateTime utc = DateTime.Parse(utcIso, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal);
            World w = World.Create(null);
            try
            {
                w.TimeScale = 0.0;
                w.SetPosition(lat, lon);
                w.SetTime(utc);
                Assert.That(w.Frame.Twilight, Is.EqualTo(phase));
                SkyInputs s = new WorldSkySource(w).Read();
                var observer = new Observer(lat, lon, w.HeightOfEyeM, w.TemperatureC, w.PressureHpa);
                double horizonDeg = -Corrections.DipArcmin(w.HeightOfEyeM) / 60.0;
                float[] d = w.Stars.DirectionsOfDate;
                double worst = 0.0;
                string worstName = "";
                int n = 0;
                for (int k = 0; k < NavStars.Count; k++)
                {
                    int i = w.Stars.NavStarFieldIndex[k];
                    if (i < 0) continue;
                    double core = CoreSky.Star(k, w.UtDays, observer).AltApparent;
                    if (core <= horizonDeg) continue;
                    Assert.That(w.AltAz(SkyTarget.NavStar(k)).AltApparent, Is.EqualTo(core).Within(1e-9), NavStars.Names[k]);

                    // Stars.shader: normalize(mul((float3x3)_SkyEquatorToWorld, dir)), then SkyApparentDir.
                    Vector3 dirTrue = s.EquatorToWorld.MultiplyVector(new Vector3(d[3 * i], d[3 * i + 1], d[3 * i + 2])).normalized;
                    Vector3 app = SkyRefraction.ApparentDir(dirTrue, s.RefractionF);
                    double alt = Math.Atan2(app.y, Math.Sqrt((double)app.x * app.x + (double)app.z * app.z)) * 180.0 / Math.PI;
                    double err = Math.Abs(alt - core) * 60.0;
                    n++;
                    if (err > worst) { worst = err; worstName = $"{NavStars.Names[k]} at {core:F3} deg"; }
                }
                TestContext.WriteLine($"{utcIso} ({phase}): {n} navigational stars above the horizon, worst |rendered - Core| = {worst:F5}' ({worstName})");
                Assert.That(n, Is.GreaterThanOrEqualTo(20));
                Assert.That(worst, Is.LessThan(ToleranceArcmin), worstName);

                // RefractionScale scales Core's refraction in World's results as in the shaders.
                w.RefractionScale = 0.5;
                w.ScrubTime(0.0);
                int vega = NavStars.IndexOf("Vega");
                var half = new Observer(lat, lon, w.HeightOfEyeM, w.TemperatureC, 0.5 * w.PressureHpa);
                Assert.That(w.AltAz(SkyTarget.NavStar(vega)).AltApparent,
                            Is.EqualTo(CoreSky.Star(vega, w.UtDays, half).AltApparent).Within(1e-9));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(w.BoatRoot.gameObject);
                UnityEngine.Object.DestroyImmediate(w.gameObject);
            }
        }

        // -1 .. 90 deg: 0.0005 deg steps to 3 deg, 0.005 deg to 15 deg, 0.02 deg above.
        static System.Collections.Generic.IEnumerable<double> TrueAltitudes()
        {
            for (int i = 0; i <= 8000; i++) yield return -1.0 + i * 0.0005;
            for (int i = 1; i <= 2400; i++) yield return 3.0 + i * 0.005;
            for (int i = 1; i <= 3750; i++) yield return 15.0 + i * 0.02;
        }
    }
}
