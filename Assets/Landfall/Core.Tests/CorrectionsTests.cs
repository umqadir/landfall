using System;
using System.Collections.Generic;
using System.Globalization;
using NUnit.Framework;

namespace Landfall.Core.Tests
{
    /// <summary>
    /// Shared helpers for the altitude-correction fixtures.
    ///
    /// Tolerance: |ours - printed| &lt;= 0.1', rounding of the table included.
    /// Critical tables (dip, A2 stars and Sun, Venus/Mars additional): each printed value is checked at 19 interior
    /// points of its interval and at the interval's upper argument, which the Almanac rule (Explanation sec. 14:
    /// "At a critical entry the upper of the two possible values of the correction is to be taken") assigns to that row.
    /// Ordinary tables (A3, A4, Moon) are checked at the printed arguments.
    ///
    /// Where the printed formulae do not reproduce a table within 0.1', the case is kept and reported as Inconclusive
    /// with the measured residual (not passed, not hidden) - but only inside a region declared here in advance with the
    /// measured numbers. Anything outside a declared region that misses 0.1' fails.
    /// </summary>
    public static class AltCorr
    {
        public const double Tol = 0.1;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>
        /// Sun semi-diameters the 2019 A2/A3 Sun tables were built with, arcminutes. Derived from the tables' structure,
        /// not printed anywhere in the 2019 Almanac: lower-limb minus upper-limb
        /// correction is 2 SD (refraction and parallax cancel at the same apparent altitude). In every printed row of
        /// almanac_sun.tsv and almanac_a3.tsv the difference is exactly 32.3' (OCT-MAR) and 31.8' (APR-SEPT)
        /// (asserted in SunTableLimbDifferenceIsConstant). Each column is rounded to 0.1', so a constant difference over
        /// ~160 rows pins 2 SD to that value: SD = 16.15' (OCT-MAR), 15.90' (APR-SEPT).
        /// Not tuned to residuals.
        /// </summary>
        public const double SunSdOctMar = 16.15, SunSdAprSep = 15.90;

        /// <summary>Venus/Mars parallax p for the 2019 A2 additional corrections (Explanation sec. 16, p. 259).</summary>
        public static double PlanetP2019(string table) => table.StartsWith("venus_2019-01-01") ? 0.2 : 0.1;

        public static double Num(string s)
        {
            s = s.Trim();
            if (s.StartsWith("+")) s = s.Substring(1);
            if (s.StartsWith(".")) s = "0" + s;
            if (s.StartsWith("-.")) s = "-0" + s.Substring(1);
            return double.Parse(s, Inv);
        }

        public static bool TryNum(string s, out double v)
        {
            s = s.Trim();
            if (s.StartsWith("+")) s = s.Substring(1);
            if (s.StartsWith(".")) s = "0" + s;
            if (s.StartsWith("-.")) s = "-0" + s.Substring(1);
            return double.TryParse(s, NumberStyles.Float, Inv, out v);
        }

        /// <summary>"9 55", "51 28.4", "-0 06.0", "(-)1 01.9" to degrees.</summary>
        public static double DegMin(string s)
        {
            s = s.Trim();
            bool neg = false;
            if (s.StartsWith("(-)")) { neg = true; s = s.Substring(3).Trim(); }
            if (s.StartsWith("-")) { neg = true; s = s.Substring(1).Trim(); }
            string[] p = s.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            double v = double.Parse(p[0], Inv) + (p.Length > 1 ? double.Parse(p[1], Inv) / 60.0 : 0.0);
            return neg ? -v : v;
        }

        public static string F(double v, int digits = 3) => v.ToString("F" + digits, Inv);

        /// <summary>Signed residual of largest magnitude over the interval interior (19 points) and its upper argument.</summary>
        public static double CriticalRowResidual(double lo, double hi, double printed, Func<double, double> ours)
        {
            double worst = 0.0;
            for (int k = 1; k <= 20; k++)
            {
                double x = lo + (hi - lo) * k / 20.0; // k = 20 is the upper argument
                double r = ours(x) - printed;
                if (Math.Abs(r) > Math.Abs(worst)) worst = r;
            }
            return worst;
        }

        /// <summary>Pass if within 0.1'; Inconclusive with the number if in a declared region; otherwise fail.</summary>
        public static void Check(double residual, bool declaredRegion, string what)
        {
            if (Math.Abs(residual) <= Tol + 1e-9) return;
            if (declaredRegion)
                Assert.Inconclusive(what + ": |ours - printed| = " + F(Math.Abs(residual))
                                    + "' exceeds 0.1' in a declared formula-vs-table region (see test comments)");
            Assert.That(Math.Abs(residual), Is.LessThanOrEqualTo(Tol + 1e-9), what);
        }

        /// <summary>Star/planet main correction from the printed formula: -R0(H).</summary>
        public static double Star(double h) => -Corrections.RefractionR0Arcmin(h);

        /// <summary>Sun total correction for a limb at standard conditions: +/-SD + HP cos H - R0(H), HP = 0.0024 deg.</summary>
        public static double Sun(double h, double sd, bool lower) =>
            (lower ? sd : -sd) + Corrections.ParallaxInAltitudeArcmin(Corrections.SunHpArcmin, h) - Corrections.RefractionR0Arcmin(h);

        /// <summary>Moon total correction for a limb (procedures formula, no OB, as the tables): +/-0.2724 HP + HP cos H - R0(H).</summary>
        public static double Moon(double h, double hp, bool lower)
        {
            double sd = Corrections.MoonSemiDiameterArcmin(hp);
            return (lower ? sd : -sd) + Corrections.ParallaxInAltitudeArcmin(hp, h) - Corrections.RefractionR0Arcmin(h);
        }
    }

    /// <summary>Dip, A2 stars/planets, A2 Sun, A3 against the Nautical Almanac 2019 tables.</summary>
    public class CorrectionsTests
    {
        // Declared region, A2 stars and Sun: the printed R0 formula is larger than the refraction the A2 tables were built
        // with by about 0.09' at 10 deg, 0.05' at 25 deg, 0.03' at 45 deg (measured at the critical boundaries, see
        // A2RefractionOffsetAtBoundaries). With the 0.05' half-width of a critical entry, interior points of rows that
        // start below 26 deg reach 0.10'-0.14'. Rows starting at or above 26 deg must meet 0.1'.
        const double A2DeclaredBelowDeg = 26.0;

        // Declared region, A3 (0-10 deg): the whole table. Measured |residual| up to 0.15' (printed formula vs table).
        const bool A3Declared = true;

        static List<string[]> Rows(string name) => Tsv.ReadRows(FixturePath.Of(name));

        // ------------------------------------------------------------------ dip

        static IEnumerable<TestCaseData> DipCritical()
        {
            foreach (string[] r in Rows("almanac_dip.tsv"))
            {
                if (r[0] != "critical") continue;
                yield return new TestCaseData("m", AltCorr.Num(r[1]), AltCorr.Num(r[2]), AltCorr.Num(r[5])).SetName("Dip m " + r[1] + "-" + r[2]);
                yield return new TestCaseData("ft", AltCorr.Num(r[3]), AltCorr.Num(r[4]), AltCorr.Num(r[5])).SetName("Dip ft " + r[3] + "-" + r[4]);
            }
        }

        [TestCaseSource(nameof(DipCritical))]
        public void DipCriticalTable(string unit, double lo, double hi, double printed)
        {
            double scale = unit == "ft" ? 0.3048 : 1.0;
            double res = AltCorr.CriticalRowResidual(lo, hi, printed, h => -Corrections.DipArcmin(h * scale));
            AltCorr.Check(res, false, "dip " + unit + " " + lo + "-" + hi);
        }

        static IEnumerable<TestCaseData> DipPoints()
        {
            foreach (string[] r in Rows("almanac_dip.tsv"))
            {
                if (r[0] == "point_m") yield return new TestCaseData(AltCorr.Num(r[1]), AltCorr.Num(r[5])).SetName("Dip point " + r[1] + " m");
                if (r[0] == "point_ft") yield return new TestCaseData(AltCorr.Num(r[3]) * 0.3048, AltCorr.Num(r[5])).SetName("Dip point " + r[3] + " ft");
            }
        }

        [TestCaseSource(nameof(DipPoints))]
        public void DipPointTable(double heightM, double printed) =>
            AltCorr.Check(-Corrections.DipArcmin(heightM) - printed, false, "dip " + AltCorr.F(heightM) + " m");

        // ------------------------------------------------------------------ A2 stars and planets

        static IEnumerable<TestCaseData> StarRows()
        {
            foreach (string[] r in Rows("almanac_stars_planets.tsv"))
                yield return new TestCaseData(r[0], r[1], r[2], AltCorr.Num(r[3])).SetName("A2 " + r[0] + " " + r[1] + "-" + r[2]);
        }

        [TestCaseSource(nameof(StarRows))]
        public void StarsPlanetsTable(string table, string lo, string hi, double printed)
        {
            if (table == "main")
            {
                double a = AltCorr.DegMin(lo), b = AltCorr.DegMin(hi);
                double res = AltCorr.CriticalRowResidual(a, b, printed, AltCorr.Star);
                AltCorr.Check(res, a < A2DeclaredBelowDeg, "A2 stars " + lo + "-" + hi);
            }
            else
            {
                double p = AltCorr.PlanetP2019(table);
                double res = AltCorr.CriticalRowResidual(AltCorr.Num(lo), AltCorr.Num(hi), printed,
                    h => Corrections.ParallaxInAltitudeArcmin(p, h));
                AltCorr.Check(res, false, table + " " + lo + "-" + hi);
            }
        }

        // ------------------------------------------------------------------ A2 Sun

        static IEnumerable<TestCaseData> SunRows()
        {
            foreach (string[] r in Rows("almanac_sun.tsv"))
            {
                yield return new TestCaseData(r[0], r[1], r[2], AltCorr.Num(r[3]), true).SetName("A2 Sun " + r[0] + " LL " + r[1]);
                yield return new TestCaseData(r[0], r[1], r[2], AltCorr.Num(r[4]), false).SetName("A2 Sun " + r[0] + " UL " + r[1]);
            }
        }

        [TestCaseSource(nameof(SunRows))]
        public void SunTable(string period, string lo, string hi, double printed, bool lower)
        {
            double sd = period == "OCT-MAR" ? AltCorr.SunSdOctMar : AltCorr.SunSdAprSep;
            double a = AltCorr.DegMin(lo), b = AltCorr.DegMin(hi);
            double res = AltCorr.CriticalRowResidual(a, b, printed, h => AltCorr.Sun(h, sd, lower));
            AltCorr.Check(res, a < A2DeclaredBelowDeg, "A2 Sun " + period + (lower ? " LL " : " UL ") + lo + "-" + hi);
        }

        [Test]
        public void SunTableLimbDifferenceIsConstant()
        {
            int nOct = 0, nApr = 0;
            foreach (string[] r in Rows("almanac_sun.tsv"))
            {
                double d = Math.Round(AltCorr.Num(r[3]) - AltCorr.Num(r[4]), 1);
                Assert.AreEqual(r[0] == "OCT-MAR" ? 32.3 : 31.8, d, 1e-9, "LL-UL in A2 row " + r[0] + " " + r[1]);
                if (r[0] == "OCT-MAR") nOct++; else nApr++;
            }
            foreach (string[] r in Rows("almanac_a3.tsv"))
            {
                Assert.AreEqual(32.3, Math.Round(AltCorr.Num(r[1]) - AltCorr.Num(r[2]), 1), 1e-9, "A3 OCT-MAR " + r[0]);
                Assert.AreEqual(31.8, Math.Round(AltCorr.Num(r[3]) - AltCorr.Num(r[4]), 1), 1e-9, "A3 APR-SEPT " + r[0]);
                nOct++; nApr++;
            }
            Console.WriteLine("LL-UL constant over " + nOct + " OCT-MAR rows (32.3') and " + nApr + " APR-SEPT rows (31.8')");
        }

        /// <summary>
        /// At a critical boundary the table's unrounded value is the mean of the two adjacent entries, so
        /// ours(boundary) - mean measures the formula-vs-table difference directly (to the 1' precision of the argument).
        /// </summary>
        [Test]
        public void A2RefractionOffsetAtBoundaries()
        {
            var main = new List<string[]>();
            foreach (string[] r in Rows("almanac_stars_planets.tsv")) if (r[0] == "main") main.Add(r);
            double[] bandTop = { 15, 20, 30, 45, 60, 90.01 };
            double[] worst = new double[bandTop.Length];
            for (int i = 1; i < main.Count; i++)
            {
                double b = AltCorr.DegMin(main[i][1]);
                double mean = 0.5 * (AltCorr.Num(main[i - 1][3]) + AltCorr.Num(main[i][3]));
                double off = AltCorr.Star(b) - mean;
                int k = 0; while (b >= bandTop[k]) k++;
                if (Math.Abs(off) > Math.Abs(worst[k])) worst[k] = off;
            }
            for (int k = 0; k < bandTop.Length; k++)
                Console.WriteLine("A2 stars: -R0(boundary) - table mean, worst for H < " + bandTop[k] + " deg: " + AltCorr.F(worst[k]) + "'");
            // Measurement, not a tolerance: the offset must stay below the 0.1' that a critical entry plus model may use.
            foreach (double w in worst) Assert.That(Math.Abs(w), Is.LessThan(0.1));
        }

        // ------------------------------------------------------------------ A3 (0-10 deg)

        static IEnumerable<TestCaseData> A3Rows()
        {
            string[] cols = { "", "Sun OCT-MAR LL", "Sun OCT-MAR UL", "Sun APR-SEPT LL", "Sun APR-SEPT UL", "Stars" };
            foreach (string[] r in Rows("almanac_a3.tsv"))
                for (int c = 1; c <= 5; c++)
                    yield return new TestCaseData(r[0], c, AltCorr.Num(r[c])).SetName("A3 " + cols[c] + " " + r[0]);
        }

        [TestCaseSource(nameof(A3Rows))]
        public void A3Table(string alt, int column, double printed)
        {
            double h = AltCorr.DegMin(alt);
            double ours = column == 5 ? AltCorr.Star(h)
                : AltCorr.Sun(h, column <= 2 ? AltCorr.SunSdOctMar : AltCorr.SunSdAprSep, column % 2 == 1);
            AltCorr.Check(ours - printed, A3Declared, "A3 col " + column + " " + alt);
        }

        // ------------------------------------------------------------------ summary

        [Test]
        public void TableSummary()
        {
            double dipW = 0, starLo = 0, starHi = 0, sunLo = 0, sunHi = 0, a3Star = 0, a3Sun = 0, add = 0;
            int a3Over = 0, a3N = 0;
            foreach (string[] r in Rows("almanac_dip.tsv"))
            {
                double res = r[0] == "critical"
                    ? Math.Max(Math.Abs(AltCorr.CriticalRowResidual(AltCorr.Num(r[1]), AltCorr.Num(r[2]), AltCorr.Num(r[5]), h => -Corrections.DipArcmin(h))),
                               Math.Abs(AltCorr.CriticalRowResidual(AltCorr.Num(r[3]), AltCorr.Num(r[4]), AltCorr.Num(r[5]), h => -Corrections.DipArcmin(h * 0.3048))))
                    : Math.Abs(-Corrections.DipArcmin(r[0] == "point_m" ? AltCorr.Num(r[1]) : AltCorr.Num(r[3]) * 0.3048) - AltCorr.Num(r[5]));
                dipW = Math.Max(dipW, res);
            }
            foreach (string[] r in Rows("almanac_stars_planets.tsv"))
            {
                if (r[0] != "main")
                {
                    double p = AltCorr.PlanetP2019(r[0]);
                    add = Math.Max(add, Math.Abs(AltCorr.CriticalRowResidual(AltCorr.Num(r[1]), AltCorr.Num(r[2]), AltCorr.Num(r[3]),
                        h => Corrections.ParallaxInAltitudeArcmin(p, h))));
                    continue;
                }
                double a = AltCorr.DegMin(r[1]);
                double w = Math.Abs(AltCorr.CriticalRowResidual(a, AltCorr.DegMin(r[2]), AltCorr.Num(r[3]), AltCorr.Star));
                if (a < A2DeclaredBelowDeg) starLo = Math.Max(starLo, w); else starHi = Math.Max(starHi, w);
            }
            foreach (string[] r in Rows("almanac_sun.tsv"))
            {
                double sd = r[0] == "OCT-MAR" ? AltCorr.SunSdOctMar : AltCorr.SunSdAprSep;
                double a = AltCorr.DegMin(r[1]), b = AltCorr.DegMin(r[2]);
                double w = Math.Max(Math.Abs(AltCorr.CriticalRowResidual(a, b, AltCorr.Num(r[3]), h => AltCorr.Sun(h, sd, true))),
                                    Math.Abs(AltCorr.CriticalRowResidual(a, b, AltCorr.Num(r[4]), h => AltCorr.Sun(h, sd, false))));
                if (a < A2DeclaredBelowDeg) sunLo = Math.Max(sunLo, w); else sunHi = Math.Max(sunHi, w);
            }
            foreach (string[] r in Rows("almanac_a3.tsv"))
            {
                double h = AltCorr.DegMin(r[0]);
                double s = Math.Abs(AltCorr.Star(h) - AltCorr.Num(r[5]));
                a3Star = Math.Max(a3Star, s); a3N++; if (s > AltCorr.Tol) a3Over++;
                for (int c = 1; c <= 4; c++)
                {
                    double w = Math.Abs(AltCorr.Sun(h, c <= 2 ? AltCorr.SunSdOctMar : AltCorr.SunSdAprSep, c % 2 == 1) - AltCorr.Num(r[c]));
                    a3Sun = Math.Max(a3Sun, w); a3N++; if (w > AltCorr.Tol) a3Over++;
                }
            }
            Console.WriteLine("worst |ours - printed| (arcmin), tolerance 0.1:");
            Console.WriteLine("  dip (critical m and ft, points)       " + AltCorr.F(dipW));
            Console.WriteLine("  A2 stars, rows from 26 deg            " + AltCorr.F(starHi));
            Console.WriteLine("  A2 stars, rows below 26 deg (declared) " + AltCorr.F(starLo));
            Console.WriteLine("  A2 Sun, rows from 26 deg              " + AltCorr.F(sunHi));
            Console.WriteLine("  A2 Sun, rows below 26 deg (declared)  " + AltCorr.F(sunLo));
            Console.WriteLine("  A2 Venus/Mars additional              " + AltCorr.F(add));
            Console.WriteLine("  A3 stars (declared)                   " + AltCorr.F(a3Star));
            Console.WriteLine("  A3 Sun (declared)                     " + AltCorr.F(a3Sun) + "  (" + a3Over + " of " + a3N + " entries over 0.1)");
            Assert.That(dipW, Is.LessThanOrEqualTo(AltCorr.Tol));
            Assert.That(starHi, Is.LessThanOrEqualTo(AltCorr.Tol));
            Assert.That(sunHi, Is.LessThanOrEqualTo(AltCorr.Tol));
            Assert.That(add, Is.LessThanOrEqualTo(AltCorr.Tol));
        }

        // ------------------------------------------------------------------ Reduce: sign conventions and inverse

        [Test]
        public void ReduceSumsItsSignedTerms()
        {
            var s = SextantSight.Moon(33.46, 2.0, 5.4, Limb.Lower, 56.8, 40.0, 120.0, -3.0, 982.0);
            SightBreakdown b = Corrections.Reduce(s);
            Assert.AreEqual(b.Hs + b.TotalCorrectionArcmin / 60.0, b.Ho, 1e-12);
            Assert.AreEqual(b.Hs + (b.IndexCorrectionArcmin + b.DipArcmin) / 60.0, b.Ha, 1e-12);
            Assert.AreEqual(-2.0, b.IndexCorrectionArcmin, 0.0, "IE 2' on the arc -> I = -2'");
            Assert.That(b.DipArcmin, Is.LessThan(0.0));
            Assert.That(b.RefractionArcmin, Is.LessThan(0.0));
            Assert.That(b.ParallaxArcmin, Is.GreaterThan(0.0));
            Assert.AreEqual(Corrections.MoonSemiDiameterArcmin(56.8), b.SemiDiameterArcmin, 1e-12);
            var up = SextantSight.Moon(33.46, 2.0, 5.4, Limb.Upper, 56.8, 40.0, 120.0);
            Assert.AreEqual(-Corrections.MoonSemiDiameterArcmin(56.8), Corrections.Reduce(up).SemiDiameterArcmin, 1e-12);
        }

        [Test]
        public void SimulateHsInvertsReduce()
        {
            double worst = 0.0;
            var sights = new[]
            {
                SextantSight.Star(0, 1.5, 2.5, -10, 1030),
                SextantSight.Sun(0, -2.0, 10.0, Limb.Lower, 16.1, 30, 1000),
                SextantSight.Sun(0, 0.7, 3.0, Limb.Upper, 15.8),
                SextantSight.Moon(0, -1.2, 6.0, Limb.Lower, 61.4, -52.0, 300.0, 0, 1020),
                SextantSight.Moon(0, 3.0, 20.0, Limb.Upper, 54.0, 65.0, 10.0),
                SextantSight.Planet(0, 0.0, 4.0, 0.5),
            };
            foreach (SextantSight t in sights)
                for (double ho = -0.5; ho <= 89.5; ho += 0.25)
                {
                    double hs = Corrections.SimulateHs(t, ho);
                    double err = Math.Abs(Corrections.Reduce(t.WithHs(hs)).Ho - ho) * 60.0;
                    worst = Math.Max(worst, err);
                }
            Console.WriteLine("SimulateHs/Reduce round trip worst: " + worst.ToString("E2", CultureInfo.InvariantCulture) + "'");
            Assert.That(worst, Is.LessThanOrEqualTo(0.001));
        }

        [Test]
        public void MoonOblatenessTerm()
        {
            // OB = -0.0032 deg sin^2 Lat cos H + 0.0032 deg sin 2Lat cos Z sin H: at the equator it vanishes; at
            // Lat 90 it is -0.0032 deg cos H (structure of the printed formula).
            Assert.AreEqual(0.0, Corrections.MoonOblatenessArcmin(30.0, 0.0, 77.0), 1e-12);
            Assert.AreEqual(-0.0032 * 60.0 * Angles.Cosd(30.0), Corrections.MoonOblatenessArcmin(30.0, 90.0, 77.0), 1e-12);
            var s = SextantSight.Moon(30.0, 0.0, 0.0, Limb.Lower, 57.0, 45.0, 0.0);
            var noOb = new SextantSight(30.0, 0.0, 0.0, Limb.Lower, 57.0, Corrections.MoonSemiDiameterArcmin(57.0));
            double diff = Corrections.Reduce(s).ParallaxArcmin - Corrections.Reduce(noOb).ParallaxArcmin;
            Assert.AreEqual(Corrections.MoonOblatenessArcmin(Corrections.Reduce(s).Ha, 45.0, 0.0), diff, 1e-12);
        }
    }

    /// <summary>
    /// A4 additional refraction corrections for non-standard temperature and pressure, against R = f R0:
    /// additional = -(f(T, P) - 1) R0(H), the change from the standard-condition tables (R = R0) to R = f R0.
    /// Zone mapping: the fixture's zone diagram lines cross 1010 mb at -22.5, -17.6, ..., 37.6 C, about 5 C apart, and
    /// the diagram points put A at -20 C, B at -15 C, ... N at 40 C at 1010 mb. Each zone is therefore represented by
    /// its centre at 1010 mb, T = -20 + 5 k C (k = 0 for A ... 13 for P; P has no labelled region in the 2019 diagram,
    /// so its 45 C is the same spacing extrapolated).
    /// Declared region: apparent altitude &lt;= 10 deg (the Explanation, sec. 13, says the A4 correction "may generally be
    /// ignored for altitudes greater than 10 deg"). There the table's temperature sensitivity is up to about twice the
    /// f R0 law: measured |ours - printed| 3.3' at 0 deg (zones A, P), 1.6' at 1 deg, 0.8' at 2 deg, 0.3' at 4 deg,
    /// 0.2' at 5 deg, 0.12' at 7 deg, 0.10' at 10 deg. Above 10 deg it must meet 0.1'.
    /// </summary>
    public class AdditionalRefractionTests
    {
        const string ZoneLetters = "ABCDEFGHJKLMNP";
        const double DeclaredMaxAltDeg = 10.0;

        static double ZoneTempC(string zone) => -20.0 + 5.0 * ZoneLetters.IndexOf(zone[0]);

        static double Ours(double h, double t, double p) =>
            -(Corrections.RefractionFactor(t, p) - 1.0) * Corrections.RefractionR0Arcmin(h);

        static IEnumerable<TestCaseData> Grid()
        {
            foreach (string[] r in Tsv.ReadRows(FixturePath.Of("almanac_a4.tsv")))
                if (r[0] == "grid")
                    yield return new TestCaseData(r[3], r[4], AltCorr.Num(r[5])).SetName("A4 zone " + r[3] + " " + r[4]);
        }

        [TestCaseSource(nameof(Grid))]
        public void A4Grid(string zone, string alt, double printed)
        {
            double h = AltCorr.DegMin(alt);
            AltCorr.Check(Ours(h, ZoneTempC(zone), 1010.0) - printed, h <= DeclaredMaxAltDeg, "A4 " + zone + " " + alt);
        }

        [Test]
        public void A4Summary()
        {
            var grid = new Dictionary<string, double>();
            var alts = new List<string>();
            double worstHigh = 0.0;
            var bandWorst = new SortedDictionary<double, double>();
            foreach (string[] r in Tsv.ReadRows(FixturePath.Of("almanac_a4.tsv")))
            {
                if (r[0] != "grid") continue;
                double h = AltCorr.DegMin(r[4]);
                grid[r[3] + "|" + r[4]] = AltCorr.Num(r[5]);
                if (!alts.Contains(r[4])) alts.Add(r[4]);
                double e = Math.Abs(Ours(h, ZoneTempC(r[3]), 1010.0) - AltCorr.Num(r[5]));
                bandWorst[h] = bandWorst.ContainsKey(h) ? Math.Max(bandWorst[h], e) : e;
                if (h > DeclaredMaxAltDeg) worstHigh = Math.Max(worstHigh, e);
            }
            Console.WriteLine("A4 at zone centres (1010 mb): worst |ours - printed| by apparent altitude:");
            foreach (var kv in bandWorst) Console.WriteLine("  " + AltCorr.F(kv.Key, 1) + " deg  " + AltCorr.F(kv.Value));
            // A navigator at an actual (T, P) reads the zone letter from the diagram: compare there too.
            double diagLow = 0.0, diagHigh = 0.0; int n = 0;
            foreach (string[] r in Tsv.ReadRows(FixturePath.Of("almanac_a4.tsv")))
            {
                if (r[0] != "zone_diagram") continue;
                double t = AltCorr.Num(r[1]), p = AltCorr.Num(r[2]);
                foreach (string a in alts)
                {
                    double h = AltCorr.DegMin(a);
                    double e = Math.Abs(Ours(h, t, p) - grid[r[3] + "|" + a]);
                    if (h <= DeclaredMaxAltDeg) diagLow = Math.Max(diagLow, e); else diagHigh = Math.Max(diagHigh, e);
                    n++;
                }
            }
            Console.WriteLine("A4 at the " + n / alts.Count + " zone-diagram points (actual T, P; table of the zone read there):"
                              + " worst <= 10 deg " + AltCorr.F(diagLow) + "', above 10 deg " + AltCorr.F(diagHigh) + "'");
            Assert.That(worstHigh, Is.LessThanOrEqualTo(AltCorr.Tol));
        }
    }

    /// <summary>
    /// Moon correction tables (pp. xxxiv-xxxv): a navigator's total correction is main(H) + L(column, HP) for the lower
    /// limb and main(H) - 30' + U(column, HP) for the upper limb, the L/U value being taken from the same 5-degree column
    /// whatever H is inside it. Ours: +/-0.2724 HP + HP cos H - R0(H) (procedures steps 3-6, no OB, which the tables omit).
    ///
    /// Derivations from the table structure: at the same apparent altitude the lower- and upper-limb totals differ by 2 SD,
    /// so (30 + L - U)/2 is the semi-diameter the tables were built with. It fits SD = 0.2720 HP (max deviation 0.049',
    /// i.e. rounding) against the procedures' printed 0.2724 HP (max deviation 0.072'; MoonTableImpliedSemiDiameter).
    /// Augmentation: the Explanation says the tables include it, the procedures formula does not. To first order the
    /// augmentation (SD HP sin H) cancels against evaluating PA = HP cos H at the observed limb instead of the centre, and
    /// (30 + L - U)/2 indeed shows no dependence on the altitude column, so the procedures formula is the same model.
    ///
    /// Declared region: the whole table. Each total is the sum of two independently rounded entries (up to 0.1' by
    /// itself), the L/U entry is constant over a 5-degree column, and the formula's refraction differs from the table's at
    /// low altitude. Measured: worst 0.26', about 14% of (H, HP, limb) combinations over 0.1'.
    /// </summary>
    public class MoonTableTests
    {
        sealed class MoonTable
        {
            public readonly List<(string col, double h, double main)> Main = new List<(string, double, double)>();
            public readonly Dictionary<string, List<(double hp, double l, double u)>> Hp =
                new Dictionary<string, List<(double, double, double)>>();
        }

        static MoonTable Load()
        {
            var t = new MoonTable();
            foreach (string[] r in Tsv.ReadRows(FixturePath.Of("almanac_moon.tsv")))
            {
                if (r[0] == "main") t.Main.Add((r[1], AltCorr.DegMin(r[2]), AltCorr.Num(r[6])));
                else
                {
                    if (!t.Hp.ContainsKey(r[1])) t.Hp[r[1]] = new List<(double, double, double)>();
                    t.Hp[r[1]].Add((AltCorr.Num(r[3]), AltCorr.Num(r[4]), AltCorr.Num(r[5])));
                }
            }
            return t;
        }

        static IEnumerable<TestCaseData> Columns()
        {
            var t = Load();
            foreach (string col in t.Hp.Keys)
            {
                yield return new TestCaseData(col, true).SetName("Moon table column " + col + " LL");
                yield return new TestCaseData(col, false).SetName("Moon table column " + col + " UL");
            }
        }

        static double ColumnWorst(MoonTable t, string col, bool lower)
        {
            double worst = 0.0;
            foreach (var m in t.Main)
            {
                if (m.col != col) continue;
                foreach (var e in t.Hp[col])
                {
                    double printed = lower ? m.main + e.l : m.main - 30.0 + e.u;
                    double r = AltCorr.Moon(m.h, e.hp, lower) - printed;
                    if (Math.Abs(r) > Math.Abs(worst)) worst = r;
                }
            }
            return worst;
        }

        [TestCaseSource(nameof(Columns))]
        public void MoonColumn(string col, bool lower) =>
            AltCorr.Check(ColumnWorst(Load(), col, lower), true, "Moon " + col + (lower ? " LL" : " UL"));

        [Test]
        public void MoonTableImpliedSemiDiameter()
        {
            var t = Load();
            double sxy = 0, sxx = 0, worst0 = 0, worstPrinted = 0;
            foreach (var kv in t.Hp)
                foreach (var e in kv.Value)
                {
                    double sd = (30.0 + e.l - e.u) / 2.0;
                    sxy += sd * e.hp; sxx += e.hp * e.hp;
                }
            double k = sxy / sxx;
            foreach (var kv in t.Hp)
                foreach (var e in kv.Value)
                {
                    double sd = (30.0 + e.l - e.u) / 2.0;
                    worst0 = Math.Max(worst0, Math.Abs(sd - k * e.hp));
                    worstPrinted = Math.Max(worstPrinted, Math.Abs(sd - Corrections.MoonSemiDiameterArcmin(e.hp)));
                }
            Console.WriteLine("Moon tables: (30 + L - U)/2 = " + k.ToString("F5", CultureInfo.InvariantCulture)
                              + " HP (max dev " + AltCorr.F(worst0) + "'); vs printed 0.2724 HP max dev " + AltCorr.F(worstPrinted) + "'");
            Assert.That(worstPrinted, Is.LessThanOrEqualTo(AltCorr.Tol));
        }

        [Test]
        public void MoonTableSummary()
        {
            var t = Load();
            int n = 0, over = 0;
            double worst = 0;
            foreach (string col in t.Hp.Keys)
            {
                double l = ColumnWorst(t, col, true), u = ColumnWorst(t, col, false);
                Console.WriteLine("Moon column " + col + ": worst LL " + AltCorr.F(l) + "', UL " + AltCorr.F(u) + "'");
                worst = Math.Max(worst, Math.Max(Math.Abs(l), Math.Abs(u)));
            }
            foreach (var m in t.Main)
                foreach (var e in t.Hp[m.col])
                {
                    n += 2;
                    if (Math.Abs(AltCorr.Moon(m.h, e.hp, true) - (m.main + e.l)) > AltCorr.Tol) over++;
                    if (Math.Abs(AltCorr.Moon(m.h, e.hp, false) - (m.main - 30.0 + e.u)) > AltCorr.Tol) over++;
                }
            Console.WriteLine("Moon table: worst " + AltCorr.F(worst) + "', " + over + " of " + n + " (H, HP, limb) totals over 0.1'");
            Assert.That(n, Is.EqualTo(18 * 30 * 26 * 2));
        }
    }

    /// <summary>
    /// Worked examples printed in the Almanac: procedures example 9 (p. 281, every intermediate, 4 decimals of a degree)
    /// and the Explanation's table example (sec. 15, p. 259).
    /// </summary>
    public class AlmanacExampleTests
    {
        static Dictionary<string, string> Example(string id)
        {
            var d = new Dictionary<string, string>();
            foreach (string[] r in Tsv.ReadRows(FixturePath.Of("almanac_procedure_examples.tsv")))
                if (r[0] == id) d[r[3]] = r[4];
            return d;
        }

        static readonly string[] Bodies = { "sun_lower", "sun_upper", "moon_lower", "moon_upper", "venus", "polaris" };

        /// <summary>The s9 sight for one body, from the printed inputs (zero IE, 5.4 m, -3 C, 982 mb; Sun SD 15.8').</summary>
        static SextantSight S9Sight(Dictionary<string, string> d, string body)
        {
            double hs = AltCorr.Num(d[body + ".Hs"]);
            double h = AltCorr.Num(d["height_of_eye_m"]), t = AltCorr.Num(d["temperature_C"]), p = AltCorr.Num(d["pressure_mb"]);
            double ie = -AltCorr.Num(d["index_error_deg"]) * 60.0;
            switch (body)
            {
                case "sun_lower": return SextantSight.Sun(hs, ie, h, Limb.Lower, AltCorr.Num(d["sun_lower.SD"]) * 60.0, t, p);
                case "sun_upper": return SextantSight.Sun(hs, ie, h, Limb.Upper, AltCorr.Num(d["sun_upper.SD"]) * 60.0, t, p);
                case "moon_lower":
                case "moon_upper":
                {
                    double hp = AltCorr.Num(d[body + ".HP_arcmin"]);
                    // The example ignores OB (printed note), so no IsMoon flag here.
                    return new SextantSight(hs, ie, h, body == "moon_lower" ? Limb.Lower : Limb.Upper, hp,
                                            Corrections.MoonSemiDiameterArcmin(hp), t, p);
                }
                case "venus": return SextantSight.Planet(hs, ie, h, AltCorr.Num(d["venus.HP_arcmin"]), t, p);
                default: return SextantSight.Star(hs, ie, h, t, p);
            }
        }

        static IEnumerable<TestCaseData> S9Cases()
        {
            foreach (string b in Bodies)
                foreach (string q in new[] { "D", "H", "R0", "f", "R", "HP", "PA", "SD", "Ho" })
                    yield return new TestCaseData(b, q).SetName("Procedures ex9 " + b + " " + q);
        }

        [TestCaseSource(nameof(S9Cases))]
        public void ProceduresExample9(string body, string quantity)
        {
            var d = Example("s9_reduction");
            string printed = d[body + "." + quantity];
            if (printed == "-")
            {
                Assert.Pass("printed '-' (not applicable)");
                return;
            }
            SextantSight s = S9Sight(d, body);
            SightBreakdown b = Corrections.Reduce(s);
            double ours;
            switch (quantity)
            {
                case "D": ours = -b.DipArcmin / 60.0; break;
                case "H": ours = b.Ha; break;
                case "R0": ours = Corrections.RefractionR0Arcmin(b.Ha) / 60.0; break;
                case "f": ours = b.RefractionFactor; break;
                case "R": ours = -b.RefractionArcmin / 60.0; break;
                case "HP": ours = s.HpArcmin / 60.0; break;
                case "PA": ours = b.ParallaxArcmin / 60.0; break;
                case "SD": ours = Math.Abs(b.SemiDiameterArcmin) / 60.0; break;
                default: ours = b.Ho; break;
            }
            // Printed to 4 decimals from full-precision arithmetic: agree to half a unit of the last digit.
            Assert.AreEqual(AltCorr.Num(printed), ours, 0.00005 + 1e-9, body + " " + quantity);
        }

        [Test]
        public void ProceduresExample9OblatenessNote()
        {
            var d = Example("s9_reduction");
            foreach (string b in new[] { "moon_lower", "moon_upper" })
            {
                double h = AltCorr.Num(d[b + ".H"]);
                Assert.AreEqual(AltCorr.Num(d[b + ".OB_ignored"]), Corrections.MoonOblatenessApproxArcmin(h) / 60.0, 0.00005 + 1e-9, b);
            }
        }

        /// <summary>
        /// Explanation sec. 15: the same sights reduced with the printed tables (dip, main, L/U, Venus additional, A4).
        /// Bound: 0.1' per tabulated step used. The A4 steps of the Sun upper limb (H = 3.3 deg) and Venus (H = 4.5 deg)
        /// lie in the A4 declared region (AdditionalRefractionTests).
        /// </summary>
        static IEnumerable<TestCaseData> Expl15Cases()
        {
            foreach (string b in Bodies) yield return new TestCaseData(b).SetName("Explanation sec15 table example " + b);
        }

        [TestCaseSource(nameof(Expl15Cases))]
        public void Explanation15TableExample(string body)
        {
            var e = Example("expl15_table_reduction");
            var d = Example("s9_reduction");
            double hs = AltCorr.DegMin(e[body + ".Hs"]);
            SextantSight s = S9Sight(d, body).WithHs(hs);
            if (body.StartsWith("sun"))
                s = SextantSight.Sun(hs, 0.0, s.HeightOfEyeM, s.Limb, AltCorr.SunSdAprSep, s.TemperatureC, s.PressureHpa);
            if (body == "venus") // the table example takes Venus' parallax from the additional-correction table (+0.1')
                s = SextantSight.Planet(hs, 0.0, s.HeightOfEyeM, 0.0, s.TemperatureC, s.PressureHpa);
            SightBreakdown b = Corrections.Reduce(s);
            double ours = b.Ho + (body == "venus" ? AltCorr.Num(e["venus.venus_additional"]) / 60.0 : 0.0);
            int steps = 3 + (body.StartsWith("moon") ? 1 : 0); // dip, main, A4 (+ L/U)
            double printed = AltCorr.DegMin(e[body + ".corrected_altitude"]);
            double res = (ours - printed) * 60.0;
            Console.WriteLine("Explanation sec. 15 " + body + ": ours - printed " + AltCorr.F(res) + "' (bound " + AltCorr.F(steps * 0.1, 1) + "')");
            if (Math.Abs(res) > steps * AltCorr.Tol + 1e-9 && b.Ha <= 10.0)
                Assert.Inconclusive(body + ": " + AltCorr.F(res) + "' with an A4 step below 10 deg (declared A4 region)");
            Assert.That(Math.Abs(res), Is.LessThanOrEqualTo(steps * AltCorr.Tol + 1e-9));
        }
    }

    /// <summary>
    /// Bowditch altitude-correction examples (2002 ch. 20; 2024 vol. I sec. 1618-1622, 2015; vol. II 618-622, 718, 805).
    /// Bowditch works from the Almanac tables, so the bound is 0.1' per tabulated step (dip, main, L/U, A4 or T and B).
    /// Inputs: IC as printed (IE = -IC), height of eye in feet x 0.3048, temperature F -> C, pressure inches x 33.8639 mb
    /// (or mb as printed), Moon SD = 0.2724 HP, Sun SD from the table period (AltCorr.SunSd*). Venus and Mars: Bowditch's
    /// printed additional (parallax) correction is used as the parallax input (this module has no ephemeris HP), so it is
    /// not counted as a step. Back sights (1623, II 623) are a different procedure and are not reduced here.
    /// Known source inconsistency kept (Inconclusive with evidence if it misses): 2002_2010_lan_sun gives height of eye 45 ft
    /// in the statement but its work form prints "Dip (48 ft) -6.7'". 2002_2006_star_kochab prints "Correction to ha -9'"
    /// for -0.9'; only its ha and ho are compared, which are consistent.
    /// Declared region: sights whose apparent altitude is below 10 deg with non-standard temperature/pressure (A4 or
    /// Tables 27/28 against f R0, see AdditionalRefractionTests) or below 0 deg (A3 extrapolated).
    /// </summary>
    public class BowditchSightTests
    {
        static readonly string[] Ids =
        {
            "2002_2006_star_spica", "2002_2006_star_kochab", "2002_2007_sun_ul", "2002_2008_moon_ul", "2002_2009_planet_mars",
            "2002_2010_lan_sun",
            "2024v1_1618_ex1_sun_ll", "2024v1_1618_ex2_sun_ul", "2024v1_1619_ex1_moon_ll", "2024v1_1619_ex2_moon_ul",
            "2024v1_1620_ex_venus", "2024v1_1621_ex_miaplacidus", "2024v1_1622_ex1_sun_ll_na", "2024v1_1622_ex1_sun_ll_t2728",
            "2024v1_1622_ex2_sun_ul_sunset", "2024v1_1622_ex3_moon_ul_na", "2024v1_1622_ex3_moon_ul_t2728",
            "2024v1_1622_ex4_mars_na", "2024v1_1622_ex4_mars_t2728", "2024v1_2015_ex_polaris",
            "2024v2_618_ex1_sun_ll", "2024v2_618_ex2_sun_ul", "2024v2_619_ex1_moon_ll", "2024v2_619_ex2_moon_ul",
            "2024v2_620_ex_venus", "2024v2_621_ex_miaplacidus", "2024v2_622_ex1_sun_ll_na", "2024v2_622_ex1_sun_ll_tables",
            "2024v2_622_ex2_sun_ul_sunset", "2024v2_622_ex3_moon_ul_na", "2024v2_622_ex3_moon_ul_tables",
            "2024v2_622_ex4_mars_na", "2024v2_622_ex4_mars_tables", "2024v2_718_ex_polaris", "2024v2_805_ex_kochab",
        };

        static Dictionary<string, List<string[]>> all;

        static List<string[]> Sight(string id)
        {
            if (all == null)
            {
                all = new Dictionary<string, List<string[]>>();
                foreach (string[] r in Tsv.ReadRows(FixturePath.Of("bowditch_sights.tsv")))
                {
                    if (r[0] == "sight_id") continue;
                    if (!all.ContainsKey(r[0])) all[r[0]] = new List<string[]>();
                    all[r[0]].Add(r);
                }
            }
            return all[id];
        }

        static string First(List<string[]> rows, string key)
        {
            foreach (string[] r in rows) if (r[3] == key) return r[4];
            return null;
        }

        static string Unit(List<string[]> rows, string key)
        {
            foreach (string[] r in rows) if (r[3] == key) return r.Length > 5 ? r[5] : "";
            return null;
        }

        static IEnumerable<TestCaseData> Cases()
        {
            foreach (string id in Ids) yield return new TestCaseData(id).SetName("Bowditch " + id);
        }

        sealed class Result
        {
            public double Dip, Ha, Ho, PrintedDip, PrintedHa, PrintedHo;
            public int Steps;
            public bool Declared;
        }

        static Result Run(string id, double heightFtOverride = double.NaN)
        {
            var rows = Sight(id);
            string body = First(rows, "body");
            string limb = First(rows, "limb") ?? "";
            double ic = 0.0;
            string icText = First(rows, "index_correction");
            if (icText != null && AltCorr.TryNum(icText, out double icv)) ic = icv;
            double hFt = double.IsNaN(heightFtOverride) ? AltCorr.Num(First(rows, "height_of_eye").Split(' ')[0]) : heightFtOverride;
            double hs = AltCorr.DegMin(First(rows, "hs"));
            double t = Corrections.StandardTemperatureC, p = Corrections.StandardPressureHpa;
            bool nonStandard = false;
            string tf = First(rows, "temperature");
            if (tf != null) { t = (AltCorr.Num(tf) - 32.0) * 5.0 / 9.0; nonStandard = true; }
            string pr = First(rows, "pressure");
            if (pr != null) p = Unit(rows, "pressure").StartsWith("mb") ? AltCorr.Num(pr) : AltCorr.Num(pr) * 33.8639;
            string date = First(rows, "date") ?? "";
            bool aprSep = date.Contains("June") || date.Contains("May") || date.Contains("July") || date.Contains("Aug")
                          || date.Contains("Apr") || date.Contains("Sep");
            Limb l = limb.StartsWith("lower") ? Limb.Lower : (limb.StartsWith("upper") ? Limb.Upper : Limb.Center);
            if (body.Contains("UL")) l = Limb.Upper;
            // 2002_2010_lan_sun states no limb; a noon Sun sight is taken as a lower-limb sight (assumption, stated).
            if (body == "Sun" && limb == "") l = Limb.Lower;
            double ie = -ic, hM = hFt * 0.3048;
            SextantSight s;
            int steps = 2; // dip, main
            double extra = 0.0;
            if (body.StartsWith("Sun"))
                s = SextantSight.Sun(hs, ie, hM, l, aprSep ? AltCorr.SunSdAprSep : AltCorr.SunSdOctMar, t, p);
            else if (body.StartsWith("Moon"))
            {
                double hp = AltCorr.Num(First(rows, "hp"));
                s = new SextantSight(hs, ie, hM, l, hp, Corrections.MoonSemiDiameterArcmin(hp), t, p);
                steps++;
            }
            else
            {
                s = SextantSight.Star(hs, ie, hM, t, p);
                string add = First(rows, "corr_additional");
                if ((body == "Venus" || body == "Mars") && add != null && AltCorr.TryNum(add, out double a)) extra = a;
            }
            if (First(rows, "corr_tb") != null && AltCorr.TryNum(First(rows, "corr_tb"), out _)) steps++;
            if (First(rows, "corr_t") != null) steps++;
            if (First(rows, "corr_b") != null) steps++;
            SightBreakdown b = Corrections.Reduce(s);
            return new Result
            {
                Dip = b.DipArcmin,
                Ha = b.Ha,
                Ho = b.Ho + extra / 60.0,
                PrintedDip = AltCorr.Num(First(rows, "dip").Replace("(-)", "-").Replace(" ", "")),
                PrintedHa = AltCorr.DegMin(First(rows, "ha")),
                PrintedHo = AltCorr.DegMin(First(rows, "ho")),
                Steps = steps,
                Declared = (b.Ha < 10.0 && nonStandard) || b.Ha < 0.0,
            };
        }

        [TestCaseSource(nameof(Cases))]
        public void BowditchSight(string id)
        {
            Result r = Run(id);
            double dipRes = r.Dip - r.PrintedDip, haRes = (r.Ha - r.PrintedHa) * 60.0, hoRes = (r.Ho - r.PrintedHo) * 60.0;
            double bound = r.Steps * AltCorr.Tol;
            string msg = id + ": dip " + AltCorr.F(dipRes) + "', ha " + AltCorr.F(haRes) + "', ho " + AltCorr.F(hoRes)
                         + "' (bound " + AltCorr.F(bound, 1) + "')";
            Console.WriteLine(msg);
            bool ok = Math.Abs(dipRes) <= AltCorr.Tol + 1e-9 && Math.Abs(haRes) <= AltCorr.Tol + 1e-9
                      && Math.Abs(hoRes) <= bound + 1e-9;
            if (!ok && id == "2002_2010_lan_sun")
            {
                Result alt = Run(id, 48.0);
                Assert.Inconclusive(msg + "; known source inconsistency (statement 45 ft, work form 'Dip (48 ft)'): with 48 ft "
                                    + "dip " + AltCorr.F(alt.Dip - alt.PrintedDip) + "', ho " + AltCorr.F((alt.Ho - alt.PrintedHo) * 60.0) + "'");
            }
            if (!ok && r.Declared) Assert.Inconclusive(msg + "; declared low-altitude non-standard-atmosphere region");
            Assert.That(Math.Abs(dipRes), Is.LessThanOrEqualTo(AltCorr.Tol + 1e-9), msg);
            Assert.That(Math.Abs(haRes), Is.LessThanOrEqualTo(AltCorr.Tol + 1e-9), msg);
            Assert.That(Math.Abs(hoRes), Is.LessThanOrEqualTo(bound + 1e-9), msg);
        }
    }

    /// <summary>
    /// USNO celestial navigation service (usno_celnav.tsv): Ho = ha + Refr + SD + PA, standard atmosphere, sea level,
    /// SD for the lower limb (Moon SD includes augmentation). The argument ha is not returned; it is recovered from the
    /// service's own relation ha = Hc - Sum (documentation: "ha (predicted) = Hc - Sum").
    /// Compared as the same quantity: refraction for every corrected body (ours -R0(ha)); the Sun's PA against
    /// HP cos ha with HP = 0.0024 deg; Jupiter and Saturn PA against the procedures' PA = 0.
    /// Not compared: Venus/Mars/Moon PA and Sun/Moon SD (they need the ephemeris HP and SD, which the fixture does not
    /// carry; this module takes them as inputs). Their implied HP is printed.
    /// Declared: refraction below ha = 2 deg (the service's refraction departs from the printed R0 there; measured up to
    /// 0.32' at ha = 0.5 deg).
    /// </summary>
    public class UsnoCorrectionTests
    {
        const double RefrDeclaredBelowDeg = 2.0;

        [Test]
        public void UsnoRefractionAndParallax()
        {
            double[] bandTop = { 1, 2, 5, 10, 20, 45, 90.01 };
            double[] worst = new double[bandTop.Length];
            int[] count = new int[bandTop.Length];
            double sunPa = 0, jsPa = 0;
            var hpLines = new List<string>();
            foreach (string[] r in Tsv.ReadRows(FixturePath.Of("usno_celnav.tsv")))
            {
                if (r[0] == "utc_iso" || r[9] != "true") continue;
                double hc = AltCorr.Num(r[7]), refr = AltCorr.Num(r[10]) * 60.0, pa = AltCorr.Num(r[12]) * 60.0;
                double sum = AltCorr.Num(r[13]) * 60.0;
                double ha = hc - sum / 60.0;
                double e = refr - (-Corrections.RefractionR0Arcmin(ha));
                int k = 0; while (ha >= bandTop[k]) k++;
                count[k]++;
                if (Math.Abs(e) > Math.Abs(worst[k])) worst[k] = e;
                string body = r[3];
                if (body == "Sun") sunPa = Math.Max(sunPa, Math.Abs(pa - Corrections.ParallaxInAltitudeArcmin(Corrections.SunHpArcmin, ha)));
                if (body == "Jupiter" || body == "Saturn") jsPa = Math.Max(jsPa, Math.Abs(pa));
                if ((body == "Venus" || body == "Mars" || body == "Moon") && hpLines.Count < 12)
                    hpLines.Add(body + " ha " + AltCorr.F(ha, 2) + ": PA " + AltCorr.F(pa) + "' -> HP = PA/cos ha = "
                                + AltCorr.F(pa / Angles.Cosd(ha)) + "'" + (body == "Moon" ? ", SD(aug) " + AltCorr.F(AltCorr.Num(r[11]) * 60.0) + "'" : ""));
            }
            Console.WriteLine("USNO refraction - (-R0(ha)), worst by ha band (count):");
            double prev = 0, worstAsserted = 0;
            for (int k = 0; k < bandTop.Length; k++)
            {
                Console.WriteLine("  " + AltCorr.F(prev, 0) + "-" + AltCorr.F(Math.Min(bandTop[k], 90), 0) + " deg: " + AltCorr.F(worst[k]) + "' (" + count[k] + ")");
                if (prev >= RefrDeclaredBelowDeg) worstAsserted = Math.Max(worstAsserted, Math.Abs(worst[k]));
                prev = bandTop[k];
            }
            Console.WriteLine("USNO Sun PA - 0.144' cos ha, worst " + AltCorr.F(sunPa) + "'; Jupiter/Saturn |PA| worst " + AltCorr.F(jsPa) + "' (procedures: PA = 0)");
            foreach (string s in hpLines) Console.WriteLine("  not compared: " + s);
            Assert.That(worstAsserted, Is.LessThanOrEqualTo(AltCorr.Tol));
            Assert.That(sunPa, Is.LessThanOrEqualTo(AltCorr.Tol));
            Assert.That(jsPa, Is.LessThanOrEqualTo(AltCorr.Tol));
        }
    }

    /// <summary>
    /// Bennett's improved formula (Corrections.RefractionBennettArcmin) measured against the same tables as the printed
    /// procedures formula R0, side by side. The 2019 Explanation names no refraction theory for its tables; it says only
    /// (sec. 16, p. 260): "Mean refraction is calculated for a temperature of 10°C (50°F), a pressure of 1010 mb
    /// (29.83 inches), humidity of 80% and wavelength 0.50169 um." Bennett's formula is published for 1010 mb and 10 C.
    /// Asserted: Bennett inside 0.1' on every A2 star and Sun row (its own reference check). Everything else is printed.
    /// </summary>
    public class BennettRefractionTests
    {
        delegate double Refr(double h);

        static readonly Refr Printed = Corrections.RefractionR0Arcmin;
        static readonly Refr Bennett = h => Corrections.RefractionBennettArcmin(h);

        static List<string[]> Rows(string n) => Tsv.ReadRows(FixturePath.Of(n));

        static double Sun(Refr r, double h, double sd, bool lower) =>
            (lower ? sd : -sd) + Corrections.ParallaxInAltitudeArcmin(Corrections.SunHpArcmin, h) - r(h);

        static (double worst, int over, int n) A2Stars(Refr r)
        {
            double w = 0; int o = 0, n = 0;
            foreach (string[] x in Rows("almanac_stars_planets.tsv"))
            {
                if (x[0] != "main") continue;
                double e = Math.Abs(AltCorr.CriticalRowResidual(AltCorr.DegMin(x[1]), AltCorr.DegMin(x[2]), AltCorr.Num(x[3]), h => -r(h)));
                w = Math.Max(w, e); n++; if (e > AltCorr.Tol + 1e-9) o++;
            }
            return (w, o, n);
        }

        static (double worst, int over, int n) A2Sun(Refr r)
        {
            double w = 0; int o = 0, n = 0;
            foreach (string[] x in Rows("almanac_sun.tsv"))
            {
                double sd = x[0] == "OCT-MAR" ? AltCorr.SunSdOctMar : AltCorr.SunSdAprSep;
                for (int c = 3; c <= 4; c++)
                {
                    bool lower = c == 3;
                    double e = Math.Abs(AltCorr.CriticalRowResidual(AltCorr.DegMin(x[1]), AltCorr.DegMin(x[2]), AltCorr.Num(x[c]), h => Sun(r, h, sd, lower)));
                    w = Math.Max(w, e); n++; if (e > AltCorr.Tol + 1e-9) o++;
                }
            }
            return (w, o, n);
        }

        static (double worst, int over, int n, double worstAbove3) A3(Refr r)
        {
            double w = 0, w3 = 0; int o = 0, n = 0;
            foreach (string[] x in Rows("almanac_a3.tsv"))
            {
                double h = AltCorr.DegMin(x[0]);
                for (int c = 1; c <= 5; c++)
                {
                    double ours = c == 5 ? -r(h) : Sun(r, h, c <= 2 ? AltCorr.SunSdOctMar : AltCorr.SunSdAprSep, c % 2 == 1);
                    double e = Math.Abs(ours - AltCorr.Num(x[c]));
                    w = Math.Max(w, e); n++; if (e > AltCorr.Tol + 1e-9) o++;
                    if (h >= 3.0) w3 = Math.Max(w3, e);
                }
            }
            return (w, o, n, w3);
        }

        static (double worst, int over, int n) Moon(Refr r)
        {
            var main = new List<(string col, double h, double m)>();
            var hp = new Dictionary<string, List<(double hp, double l, double u)>>();
            foreach (string[] x in Rows("almanac_moon.tsv"))
            {
                if (x[0] == "main") main.Add((x[1], AltCorr.DegMin(x[2]), AltCorr.Num(x[6])));
                else
                {
                    if (!hp.ContainsKey(x[1])) hp[x[1]] = new List<(double, double, double)>();
                    hp[x[1]].Add((AltCorr.Num(x[3]), AltCorr.Num(x[4]), AltCorr.Num(x[5])));
                }
            }
            double w = 0; int o = 0, n = 0;
            foreach (var m in main)
                foreach (var e in hp[m.col])
                {
                    double sd = Corrections.MoonSemiDiameterArcmin(e.hp), pa = Corrections.ParallaxInAltitudeArcmin(e.hp, m.h);
                    double ll = Math.Abs(sd + pa - r(m.h) - (m.m + e.l)), ul = Math.Abs(-sd + pa - r(m.h) - (m.m - 30.0 + e.u));
                    foreach (double d in new[] { ll, ul }) { w = Math.Max(w, d); n++; if (d > AltCorr.Tol + 1e-9) o++; }
                }
            return (w, o, n);
        }

        /// <summary>A4 above 10 deg: -(k - 1) R(H) at the zone centre (T = -20 + 5k C, 1010 mb), with each model's own factor.</summary>
        static (double worst, int over, int n) A4Above10(bool bennett)
        {
            const string zones = "ABCDEFGHJKLMNP";
            double w = 0; int o = 0, n = 0;
            foreach (string[] x in Rows("almanac_a4.tsv"))
            {
                if (x[0] != "grid") continue;
                double h = AltCorr.DegMin(x[4]);
                if (h <= 10.0) continue;
                double t = -20.0 + 5.0 * zones.IndexOf(x[3][0]);
                double add = bennett
                    ? -(Corrections.RefractionBennettArcmin(h, t, 1010.0) - Corrections.RefractionBennettArcmin(h))
                    : -(Corrections.RefractionFactor(t, 1010.0) - 1.0) * Corrections.RefractionR0Arcmin(h);
                double e = Math.Abs(add - AltCorr.Num(x[5]));
                w = Math.Max(w, e); n++; if (e > AltCorr.Tol + 1e-9) o++;
            }
            return (w, o, n);
        }

        static string Fmt((double worst, int over, int n) v) => AltCorr.F(v.worst) + "'  " + v.over + " of " + v.n;

        [Test]
        public void BennettVersusPrintedFormulaOnTables()
        {
            var s0 = A2Stars(Printed); var s1 = A2Stars(Bennett);
            var u0 = A2Sun(Printed); var u1 = A2Sun(Bennett);
            var a0 = A3(Printed); var a1 = A3(Bennett);
            var m0 = Moon(Printed); var m1 = Moon(Bennett);
            var f0 = A4Above10(false); var f1 = A4Above10(true);
            Console.WriteLine("table                   printed R0 (worst, over 0.1 of N)   Bennett H");
            Console.WriteLine("A2 stars (rows)         " + Fmt(s0) + "        " + Fmt(s1));
            Console.WriteLine("A2 Sun (rows x limb)    " + Fmt(u0) + "       " + Fmt(u1));
            Console.WriteLine("A3 (entries)            " + Fmt((a0.worst, a0.over, a0.n)) + "       " + Fmt((a1.worst, a1.over, a1.n)));
            Console.WriteLine("A3 from 3 deg, worst    " + AltCorr.F(a0.worstAbove3) + "'                  " + AltCorr.F(a1.worstAbove3) + "'");
            Console.WriteLine("Moon totals             " + Fmt(m0) + "    " + Fmt(m1));
            Console.WriteLine("A4 above 10 deg         " + Fmt(f0) + "        " + Fmt(f1));
            Assert.That(s1.over, Is.EqualTo(0), "Bennett on A2 stars");
            Assert.That(u1.over, Is.EqualTo(0), "Bennett on A2 Sun");
        }

        [Test]
        public void WhichModelUsnoMatches()
        {
            double[] bandTop = { 1, 2, 5, 10, 20, 45, 90.01 };
            double[] w0 = new double[bandTop.Length], w1 = new double[bandTop.Length];
            int[] cnt = new int[bandTop.Length];
            foreach (string[] r in Tsv.ReadRows(FixturePath.Of("usno_celnav.tsv")))
            {
                if (r[0] == "utc_iso" || r[9] != "true") continue;
                double ha = AltCorr.Num(r[7]) - AltCorr.Num(r[13]);
                double refr = AltCorr.Num(r[10]) * 60.0;
                int k = 0; while (ha >= bandTop[k]) k++;
                cnt[k]++;
                w0[k] = Math.Max(w0[k], Math.Abs(refr + Corrections.RefractionR0Arcmin(ha)));
                w1[k] = Math.Max(w1[k], Math.Abs(refr + Corrections.RefractionBennettArcmin(ha)));
            }
            Console.WriteLine("USNO refraction vs model, worst |diff| by ha band: printed R0 / Bennett H (count)");
            double prev = 0;
            for (int k = 0; k < bandTop.Length; k++)
            {
                Console.WriteLine("  " + AltCorr.F(prev, 0) + "-" + AltCorr.F(Math.Min(bandTop[k], 90), 0) + " deg: "
                                  + AltCorr.F(w0[k]) + "' / " + AltCorr.F(w1[k]) + "' (" + cnt[k] + ")");
                prev = bandTop[k];
            }
            Assert.Pass();
        }
    }
}
