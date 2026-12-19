using System;
using System.Collections.Generic;
using System.Globalization;
using NUnit.Framework;

namespace Landfall.Core.Tests
{
    /// <summary>
    /// Property tests of the rendering visibility model, and anchors from the cited sources (Fixtures/visibility_anchors.tsv).
    /// Model conventions used to turn the sources' words into checks (choices, stated here):
    /// "the brightest stars are visible" = limiting magnitude at least 1.0 (first magnitude);
    /// "the sea horizon is clearly defined" / "generally not visible" = HorizonContrast above / below 0.5;
    /// Bowditch's "most effective period" 3-9 deg below = HorizonContrast at least 0.9, "generally too dark" at -12 = below 0.9;
    /// "full night has set in" at -18 = limiting magnitude within 0.1 mag of the night value;
    /// agreement with Patat's Paranal V twilight fit = within 1.0 mag (a different site; Paranal is ~30% darker than a
    /// low-altitude site). Note the model's one fitted constant (Visibility.TwilightZenithFactor) is fitted to the same
    /// Patat polynomial over zeta = 95..100, so the 95 and 100 anchors check the fit and the shape, and 105 is outside it;
    /// agreement of Crumey eq. 34 (used here, full range) with his eq. 53/54 (scotopic
    /// only) = within 0.1 mag.
    /// </summary>
    public class VisibilityTests
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        static IEnumerable<TestCaseData> Anchors()
        {
            foreach (string[] r in Tsv.ReadRows(FixturePath.Of("visibility_anchors.tsv")))
                yield return new TestCaseData((object)r).SetName("Visibility anchor " + r[0]);
        }

        static double D(string s) => double.Parse(s, Inv);

        static double[] Nums(string s)
        {
            string[] p = s.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var v = new double[p.Length];
            for (int i = 0; i < p.Length; i++) v[i] = D(p[i]);
            return v;
        }

        /// <summary>Luminance (cd m^-2) from surface brightness, inverting Crumey's mu = -2.5 log B + 12.58.</summary>
        static double LuminanceFromMu(double mu) => Math.Pow(10.0, (12.58 - mu) / 2.5);

        [TestCaseSource(nameof(Anchors))]
        public void Anchor(string[] r)
        {
            string check = r[1];
            double sun = r[2].Length > 0 ? D(r[2]) : 0, moon = r[3].Length > 0 ? D(r[3]) : 0, frac = r[4].Length > 0 ? D(r[4]) : 0;
            string what = r[0] + " (" + r[6] + " p. " + r[7] + ")";
            switch (check)
            {
                case "night_sky_luminance_cd_m2":
                {
                    double b = Visibility.SkyLuminanceCdM2(sun, moon, frac);
                    Console.WriteLine(what + ": " + b.ToString("E4", Inv) + " cd/m2");
                    Assert.AreEqual(D(r[5]), b, 0.01 * D(r[5]), what);
                    break;
                }
                case "night_sky_mag_arcsec2":
                    Assert.AreEqual(D(r[5]), Visibility.SkyBrightnessMagArcsec2(sun, moon, frac), 0.01, what);
                    break;
                case "limit_for_dark_sky_F1":
                {
                    double m = Visibility.LimitingMagnitudeForLuminance(LuminanceFromMu(21.83), 1.0);
                    Console.WriteLine(what + ": eq. 34 gives " + m.ToString("F3", Inv) + " vs eq. 53 " + r[5]);
                    Assert.AreEqual(D(r[5]), m, 0.1, what);
                    break;
                }
                case "night_limiting_magnitude":
                {
                    double m = Visibility.LimitingMagnitude(sun, moon, frac);
                    Console.WriteLine(what + ": " + m.ToString("F3", Inv) + " vs " + r[5]);
                    Assert.AreEqual(D(r[5]), m, 0.1, what);
                    break;
                }
                case "limit_for_mu_F1":
                {
                    double[] c = Nums(r[5]);
                    double eq54 = c[0] * c[2] + c[1];
                    double m = Visibility.LimitingMagnitudeForLuminance(LuminanceFromMu(c[2]), 1.0);
                    Console.WriteLine(what + ": eq. 34 " + m.ToString("F3", Inv) + " vs eq. 54 " + eq54.ToString("F3", Inv));
                    Assert.AreEqual(eq54, m, 0.1, what);
                    break;
                }
                case "brightest_stars_visible":
                {
                    double m = Visibility.LimitingMagnitude(sun, moon, frac);
                    Console.WriteLine(what + ": limiting magnitude " + m.ToString("F2", Inv));
                    Assert.That(m, Is.GreaterThanOrEqualTo(1.0), what);
                    break;
                }
                case "horizon_usable":
                case "horizon_not_usable":
                case "horizon_best":
                case "horizon_not_best":
                {
                    double c = Visibility.HorizonContrast(sun, moon, frac);
                    Console.WriteLine(what + ": horizon contrast " + c.ToString("F3", Inv));
                    if (check == "horizon_usable") Assert.That(c, Is.GreaterThan(0.5), what);
                    if (check == "horizon_not_usable") Assert.That(c, Is.LessThan(0.5), what);
                    if (check == "horizon_best") Assert.That(c, Is.GreaterThanOrEqualTo(0.9 - 1e-9), what);
                    if (check == "horizon_not_best") Assert.That(c, Is.LessThan(0.9), what);
                    break;
                }
                case "full_night":
                {
                    double m = Visibility.LimitingMagnitude(sun, moon, frac), night = Visibility.LimitingMagnitude(-90, -90, 0);
                    Console.WriteLine(what + ": " + m.ToString("F3", Inv) + " vs night " + night.ToString("F3", Inv));
                    Assert.AreEqual(night, m, 0.1, what);
                    break;
                }
                case "twilight_mag_arcsec2":
                {
                    double[] c = Nums(r[5]);
                    double x = (90.0 - sun) - 95.0;
                    double patat = c[0] + c[1] * x + c[2] * x * x;
                    double ours = Visibility.SkyBrightnessMagArcsec2(sun, moon, frac);
                    Console.WriteLine(what + ": model " + ours.ToString("F2", Inv) + " vs Patat V " + patat.ToString("F2", Inv)
                                      + " mag/arcsec2 (diff " + (ours - patat).ToString("F2", Inv) + ")");
                    Assert.AreEqual(patat, ours, 1.0, what);
                    break;
                }
                default:
                    Assert.Fail("unknown check " + check);
                    break;
            }
        }

        [Test]
        public void MonotoneAndSmoothInSunAltitude()
        {
            foreach (var (moonAlt, frac) in new[] { (-90.0, 0.0), (30.0, 1.0), (10.0, 0.5), (60.0, 0.1) })
            {
                double prevB = 0, prevM = double.PositiveInfinity, prevC = -1;
                for (int i = 0; i <= 18000; i++)
                {
                    double sun = -90.0 + i * 0.01;
                    double b = Visibility.SkyLuminanceCdM2(sun, moonAlt, frac);
                    double m = Visibility.LimitingMagnitude(sun, moonAlt, frac);
                    double c = Visibility.HorizonContrast(sun, moonAlt, frac);
                    Assert.That(double.IsNaN(b) || double.IsNaN(m) || double.IsNaN(c), Is.False, "finite at " + sun);
                    Assert.That(c, Is.InRange(0.0, 1.0));
                    Assert.That(b, Is.GreaterThanOrEqualTo(prevB * (1 - 1e-14)), "luminance non-decreasing at sun " + sun);
                    Assert.That(m, Is.LessThanOrEqualTo(prevM + 1e-12), "limit non-increasing at sun " + sun);
                    Assert.That(c, Is.GreaterThanOrEqualTo(prevC - 1e-12), "contrast non-decreasing at sun " + sun);
                    // No jumps: one 0.01 deg step never changes log luminance by more than 0.05 dex.
                    if (i > 0) Assert.That(Math.Log10(b / prevB), Is.LessThan(0.05), "smooth at sun " + sun);
                    prevB = b; prevM = m; prevC = c;
                }
            }
        }

        /// <summary>The threshold is Crumey's eq. 34 (eq. 28 values, re-typed here from the excerpt) except across its dip.</summary>
        [Test]
        public void ThresholdIsEq34ExceptAcrossItsDip()
        {
            double prev = 0.0, maxRaw = 0.0;
            int flat = 0;
            for (int i = 0; i <= 100000; i++)
            {
                double b = Math.Pow(10.0, -6.0 + i * 1e-4);
                double t = Visibility.ThresholdIlluminanceLux(b);
                double b2 = Math.Sqrt(b), b4 = Math.Sqrt(b2);
                double raw = Math.Sqrt(5.949e-8 * b2 - 2.389e-7 * b2 * b4 + 2.459e-7 * b) + 4.120e-4 * b4 - 4.225e-4 * b2;
                raw *= raw;
                maxRaw = Math.Max(maxRaw, raw);
                Assert.That(t, Is.GreaterThanOrEqualTo(prev), "monotone at B = " + b);
                Assert.AreEqual(maxRaw, t, 1e-6 * maxRaw, "running maximum of eq. 34 at B = " + b);
                if (Math.Abs(t - raw) > 1e-6 * raw) flat++;
                prev = t;
            }
            Console.WriteLine("eq. 34 held flat over " + flat + " of 100001 log-spaced B values (the 0.0216-0.047 cd/m2 dip)");
        }

        [Test]
        public void MoonBrightensTheSky()
        {
            for (double sun = -30; sun <= -6; sun += 3)
            {
                double prev = Visibility.SkyLuminanceCdM2(sun, 40.0, 0.0);
                for (double k = 0.05; k <= 1.0001; k += 0.05)
                {
                    double b = Visibility.SkyLuminanceCdM2(sun, 40.0, k);
                    Assert.That(b, Is.GreaterThanOrEqualTo(prev), "phase " + k);
                    prev = b;
                }
                prev = 0;
                for (double alt = -10; alt <= 90; alt += 0.5)
                {
                    double b = Visibility.SkyLuminanceCdM2(sun, alt, 1.0);
                    Assert.That(b, Is.GreaterThanOrEqualTo(prev), "moon altitude " + alt);
                    prev = b;
                }
            }
        }

        [Test]
        public void ProfilePrint()
        {
            Console.WriteLine("TwilightZenithFactor (fitted to Patat V, zeta 95-100) = " + Visibility.TwilightZenithFactor.ToString("F4", Inv));
            Console.WriteLine("sun_alt  lux        B cd/m2    mu     m_lim  horizon  (Moon down) | full Moon at 40 deg: m_lim horizon");
            for (double sun = 30; sun >= -24; sun -= 3)
                Console.WriteLine(sun.ToString("F0", Inv).PadLeft(6) + "  "
                                  + Visibility.HorizontalIlluminanceLux(sun, -90, 0).ToString("E2", Inv) + "  "
                                  + Visibility.SkyLuminanceCdM2(sun, -90, 0).ToString("E2", Inv) + "  "
                                  + Visibility.SkyBrightnessMagArcsec2(sun, -90, 0).ToString("F2", Inv) + "  "
                                  + Visibility.LimitingMagnitude(sun, -90, 0).ToString("F2", Inv) + "  "
                                  + Visibility.HorizonContrast(sun, -90, 0).ToString("F3", Inv) + " | "
                                  + Visibility.LimitingMagnitude(sun, 40, 1).ToString("F2", Inv) + "  "
                                  + Visibility.HorizonContrast(sun, 40, 1).ToString("F3", Inv));
            Assert.Pass();
        }
    }
}
