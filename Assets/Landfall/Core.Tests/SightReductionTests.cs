using System;
using System.Collections.Generic;
using System.Globalization;
using NUnit.Framework;

namespace Landfall.Core.Tests
{
    /// <summary>Parsing helpers for the sight-reduction fixtures (Almanac, Pub. 229, Bowditch).</summary>
    internal static class SrFixtures
    {
        public static double Num(string s) => double.Parse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture);

        /// <summary>Number of decimal places in a printed number (for half-unit tolerances).</summary>
        public static int Decimals(string s)
        {
            s = s.Trim();
            int dot = s.IndexOf('.');
            return dot < 0 ? 0 : s.Length - dot - 1;
        }

        /// <summary>Half a unit in the last printed place.</summary>
        public static double HalfUnit(string s) => 0.5 * Math.Pow(10.0, -Decimals(s));

        /// <summary>
        /// Angle printed as degrees and minutes in any of the fixture styles ("47 13.6", "N74 10.6", "S 11 08.4",
        /// "39N", "41 00.0S", "-16 53.6", "35 13.1 + 0.5 = 35 13.6", "D:MM.M", "40 42'S", "340.4 T").
        /// Hemisphere S or W makes it negative. Text after the last '=' is used when present.
        /// </summary>
        public static double Angle(string s)
        {
            int eq = s.LastIndexOf('=');
            if (eq >= 0) s = s.Substring(eq + 1);
            s = s.Replace("'", " ").Replace("′", " ").Replace("°", " ").Replace(":", " ").Trim();
            double sign = 1.0;
            var clean = new System.Text.StringBuilder();
            foreach (char ch in s)
            {
                if (ch == 'S' || ch == 'W') { sign = -sign; clean.Append(' '); }
                else if (ch == 'N' || ch == 'E' || ch == 'T') clean.Append(' ');
                else clean.Append(ch);
            }

            string[] parts = clean.ToString().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            bool neg = parts[0].StartsWith("-");
            double deg = Math.Abs(Num(parts[0]));
            double min = parts.Length > 1 ? Num(parts[1]) : 0.0;
            double v = deg + min / 60.0;
            return (neg ? -v : v) * sign;
        }

        /// <summary>True when a printed angle carries a hemisphere letter.</summary>
        public static bool HasHemisphere(string s)
        {
            int eq = s.LastIndexOf('=');
            if (eq >= 0) s = s.Substring(eq + 1);
            return s.IndexOfAny(new[] { 'N', 'S', 'E', 'W' }) >= 0;
        }

        /// <summary>Signed angular difference a - b reduced to (-180, 180].</summary>
        public static double AngDiff(double a, double b) => Angles.Norm180(a - b);

        /// <summary>Sight-id keyed Bowditch records: key -> list of (value, note) in file order.</summary>
        public static Dictionary<string, Dictionary<string, List<string[]>>> Bowditch()
        {
            var all = new Dictionary<string, Dictionary<string, List<string[]>>>();
            bool header = true;
            foreach (string[] row in Tsv.ReadRows(FixturePath.Of("bowditch_sights.tsv")))
            {
                if (header) { header = false; continue; }
                if (!all.TryGetValue(row[0], out var rec))
                    all[row[0]] = rec = new Dictionary<string, List<string[]>>();
                if (!rec.TryGetValue(row[3], out var list)) rec[row[3]] = list = new List<string[]>();
                list.Add(new[] { row[4], row.Length > 5 ? row[5] : "" });
            }

            return all;
        }

        public static string Last(Dictionary<string, List<string[]>> rec, string key)
        {
            return rec.TryGetValue(key, out var list) ? list[list.Count - 1][0] : null;
        }

        public static string F(double v, int dp = 4) => v.ToString("F" + dp, CultureInfo.InvariantCulture);

        /// <summary>Hours of day from "20h 39m 23s", "08h41m55s", "June 2 8h24m03s".</summary>
        public static double Hours(string s)
        {
            var m = System.Text.RegularExpressions.Regex.Match(s, @"(\d+)h\s*(\d+)m\s*(\d+)s");
            return Num(m.Groups[1].Value) + Num(m.Groups[2].Value) / 60.0 + Num(m.Groups[3].Value) / 3600.0;
        }

        /// <summary>The Almanac's printed algorithm (section 6, steps 2-4), kept literally for the equivalence test.</summary>
        public static void PrintedHcZ(double lat, double dec, double lha, out double hc, out double z)
        {
            double S = Angles.Sind(dec);
            double C = Angles.Cosd(dec) * Angles.Cosd(lha);
            hc = Angles.Asind(S * Angles.Sind(lat) + C * Angles.Cosd(lat));
            double X = (S * Angles.Cosd(lat) - C * Angles.Sind(lat)) / Angles.Cosd(hc);
            if (X > 1) X = 1;
            if (X < -1) X = -1;
            double A = Angles.Acosd(X);
            z = lha > 180.0 ? A : 360.0 - A;
        }
    }

    /// <summary>Hc, Zn and intercept against the Almanac's formulas and worked example, USNO and Bowditch.</summary>
    public class SightReductionTests
    {
        static Dictionary<string, string> AlmanacExample(string id)
        {
            var d = new Dictionary<string, string>();
            foreach (string[] row in Tsv.ReadRows(FixturePath.Of("almanac_procedure_examples.tsv")))
                if (row[0] == id) d[row[3]] = row[4];
            return d;
        }

        static void AssertPrinted(string name, double ours, string printed, double tol, ref double worstUnits)
        {
            double exp = SrFixtures.Num(printed);
            double err = Math.Abs(ours - exp);
            double unit = Math.Pow(10.0, -SrFixtures.Decimals(printed));
            worstUnits = Math.Max(worstUnits, err / unit);
            Assert.That(err, Is.LessThanOrEqualTo(tol + 1e-12), name + ": ours " + ours.ToString("R", CultureInfo.InvariantCulture) + " printed " + printed);
        }

        [Test]
        public void AlmanacSection7Example()
        {
            var ex = AlmanacExample("s7_hc_z");
            double gha = SrFixtures.Num(ex["GHA_deg"]), dec = SrFixtures.Num(ex["Dec_deg"]);
            double lat = SrFixtures.Num(ex["Lat_deg"]), lon = SrFixtures.Num(ex["Long_deg"]);
            double lha = SightReduction.Lha(gha, lon);
            SightReduction.HcZn(lat, dec, lha, out double hc, out double zn);

            double S = Angles.Sind(dec), C = Angles.Cosd(dec) * Angles.Cosd(lha);
            double X = (S * Angles.Cosd(lat) - C * Angles.Sind(lat)) / Angles.Cosd(hc);
            double worst = 0;
            void Check(string key, double v) => AssertPrinted(key, v, ex[key], SrFixtures.HalfUnit(ex[key]), ref worst);
            Check("LHA_deg", lha);
            Check("S", S);
            Check("cos_Dec", Angles.Cosd(dec));
            Check("cos_LHA", Angles.Cosd(lha));
            Check("C", C);
            Check("sin_Lat", Angles.Sind(lat));
            Check("cos_Lat", Angles.Cosd(lat));
            Check("sin_Hc", Angles.Sind(hc));
            Check("Hc_deg", hc);
            Check("cos_Hc", Angles.Cosd(hc));
            Check("X", X);
            Check("A_deg", Angles.Acosd(X));
            Check("Z_deg", zn);
            Console.WriteLine("Almanac section 7 example: worst error " + SrFixtures.F(worst, 3) + " units of the last printed digit");
        }

        [Test]
        public void AtanFormMatchesPrintedAlmanacForm()
        {
            double worstHc = 0, worstZ = 0;
            int n = 0;
            for (double lat = -89; lat <= 89; lat += 7)
            for (double dec = -88; dec <= 88; dec += 11)
            for (double lha = 0.5; lha < 360; lha += 13)
            {
                SightReduction.HcZn(lat, dec, lha, out double hc, out double zn);
                SrFixtures.PrintedHcZ(lat, dec, lha, out double hc2, out double z2);
                worstHc = Math.Max(worstHc, Math.Abs(hc - hc2));
                if (Math.Abs(hc2) < 89.0) worstZ = Math.Max(worstZ, Math.Abs(SrFixtures.AngDiff(zn, z2)));
                n++;
            }

            Console.WriteLine("atan2 form vs printed Almanac form over " + n + " cases: Hc " + worstHc.ToString("E2", CultureInfo.InvariantCulture)
                + " deg, Z " + worstZ.ToString("E2", CultureInfo.InvariantCulture) + " deg (|Hc| < 89)");
            Assert.That(worstHc, Is.LessThan(1e-9));
            Assert.That(worstZ, Is.LessThan(1e-6));
        }

        [Test]
        public void ZenithPolesAndMeridian()
        {
            SightReduction.HcZn(23.5, 23.5, 0.0, out double hc, out double zn);
            Assert.That(hc, Is.EqualTo(90.0));
            Assert.That(double.IsNaN(zn), Is.False);

            // 1e-7 deg from the zenith, body due north: Hc is exact to the spacing of doubles near 90 (1.4e-14),
            // where an arcsine of sin Hc would lose about half the digits (error ~1e-8 deg).
            SightReduction.HcZn(10.0, 10.0 + 1e-7, 0.0, out hc, out zn);
            Assert.That(90.0 - hc, Is.EqualTo(1e-7).Within(2e-14));
            Assert.That(zn, Is.EqualTo(0.0));
            SightReduction.HcZn(10.0, 10.0, 1e-6, out hc, out zn);
            Assert.That(zn, Is.EqualTo(270.0).Within(1e-6)); // just west of the zenith, the body bears west

            // Upper and lower transits: exact cardinal azimuths.
            SightReduction.HcZn(40.0, 10.0, 0.0, out hc, out zn);
            Assert.That(hc, Is.EqualTo(60.0).Within(1e-12));
            Assert.That(zn, Is.EqualTo(180.0));
            SightReduction.HcZn(40.0, 60.0, 0.0, out hc, out zn);
            Assert.That(hc, Is.EqualTo(70.0).Within(1e-12));
            Assert.That(zn, Is.EqualTo(0.0));
            SightReduction.HcZn(60.0, 70.0, 180.0, out hc, out zn);
            Assert.That(hc, Is.EqualTo(40.0).Within(1e-12));
            Assert.That(zn, Is.EqualTo(0.0));
            SightReduction.HcZn(-60.0, -70.0, 180.0, out hc, out zn);
            Assert.That(hc, Is.EqualTo(40.0).Within(1e-12));
            Assert.That(zn, Is.EqualTo(180.0));

            // Poles: Hc = +-Dec; Zn follows Pub. 229's stated pole convention Z = 180 - LHA
            // (reference/raw/pub229/intro_vol1.txt, E.1), converted with the N./S. Lat. rules.
            SightReduction.HcZn(90.0, 20.0, 30.0, out hc, out zn);
            Assert.That(hc, Is.EqualTo(20.0).Within(1e-12));
            Assert.That(zn, Is.EqualTo(360.0 - (180.0 - 30.0)).Within(1e-12));
            SightReduction.HcZn(-90.0, 20.0, 30.0, out hc, out zn);
            Assert.That(hc, Is.EqualTo(-20.0).Within(1e-12));
            Assert.That(zn, Is.EqualTo(180.0 + (180.0 - 30.0)).Within(1e-12));

            // Nadir.
            SightReduction.HcZn(30.0, -30.0, 180.0, out hc, out zn);
            Assert.That(hc, Is.EqualTo(-90.0));
            Assert.That(double.IsNaN(zn), Is.False);
        }

        [Test]
        public void LhaAndIntercept()
        {
            Assert.That(SightReduction.Lha(53.0, -16.0), Is.EqualTo(37.0));
            Assert.That(SightReduction.Lha(10.0, -20.0), Is.EqualTo(350.0));
            Assert.That(SightReduction.Lha(350.0, 170.0), Is.EqualTo(160.0));
            Assert.That(SightReduction.InterceptNm(30.5, 30.0), Is.EqualTo(30.0).Within(1e-12));
            Assert.That(SightReduction.InterceptNm(30.0, 30.5), Is.EqualTo(-30.0).Within(1e-12));
        }

        [Test]
        public void UsnoCelnavHcZn()
        {
            double worstHc = 0, worstZn = 0;
            string worstAt = "";
            int n = 0;
            bool header = true;
            foreach (string[] r in Tsv.ReadRows(FixturePath.Of("usno_celnav.tsv")))
            {
                if (header) { header = false; continue; }
                double lat = SrFixtures.Num(r[1]), lon = SrFixtures.Num(r[2]);
                double gha = SrFixtures.Num(r[5]), dec = SrFixtures.Num(r[6]);
                double hcExp = SrFixtures.Num(r[7]), znExp = SrFixtures.Num(r[8]);
                SightReduction.HcZn(lat, dec, SightReduction.Lha(gha, lon), out double hc, out double zn);
                double eh = Math.Abs(hc - hcExp) * 60.0;
                double ez = Math.Abs(SrFixtures.AngDiff(zn, znExp)) * 60.0;
                if (eh > worstHc) { worstHc = eh; worstAt = r[0] + " " + r[3]; }
                worstZn = Math.Max(worstZn, ez);
                n++;
                Assert.That(eh, Is.LessThanOrEqualTo(0.1), r[0] + " " + r[3] + " Hc");
                Assert.That(ez, Is.LessThanOrEqualTo(0.1), r[0] + " " + r[3] + " Zn");
            }

            Console.WriteLine("USNO celnav: " + n + " rows, worst Hc " + worstHc.ToString("E2", CultureInfo.InvariantCulture)
                + "' (" + worstAt + "), worst Zn " + worstZn.ToString("E2", CultureInfo.InvariantCulture) + "'");
            Assert.That(n, Is.GreaterThan(1000));
        }

        // ---------------- Bowditch ----------------

        // Pub. 229 E.1 (reference/raw/pub229/intro_vol1.txt): interpolated altitude max error 0.19' when second
        // differences are negligible, 0.31' when the second-difference correction is included; azimuth angle
        // interpolated linearly to about 0.2 deg. Tabular entries: 0.05' / 0.05 deg rounding.
        const double Pub229LinearHcArcmin = 0.19;
        const double Pub229DsdHcArcmin = 0.31;
        const double Pub229ZDeg = 0.2;
        const double ContractArcmin = 0.1;

        // sight_id, Hc tolerance (arcmin), Z treatment: "interp" = printed Z interpolated for Dec, "whole" = printed Z is
        // the tabular Z for the whole-degree Dec argument (the 2002 edition examples do not interpolate Z).
        static readonly object[][] BowditchPub229Cases =
        {
            new object[] { "2002_2006_star_spica", Pub229LinearHcArcmin, "whole" },
            new object[] { "2002_2006_star_kochab", Pub229LinearHcArcmin, "whole" },
            new object[] { "2002_2007_sun_ul", Pub229LinearHcArcmin, "whole" },
            new object[] { "2024v1_2007_ex_formula", Pub229LinearHcArcmin, "interp" },
            new object[] { "2024v1_2009_ex_dsd", Pub229DsdHcArcmin, "interp" },
            new object[] { "2024v1_2010_fix_spica", Pub229LinearHcArcmin, "interp" },
            new object[] { "2024v1_2010_fix_regulus", Pub229LinearHcArcmin, "interp" },
            new object[] { "2024v1_2010_fix_procyon", Pub229LinearHcArcmin, "interp" },
            new object[] { "2024v1_2010_fix_canopus", Pub229LinearHcArcmin, "interp" },
            new object[] { "2024v2_805_ex_kochab", Pub229LinearHcArcmin, "interp" },
        };

        static void BowditchInputs(Dictionary<string, List<string[]>> rec, out double lat, out double dec, out double lha)
        {
            string latS = SrFixtures.Last(rec, "assumed_lat") ?? SrFixtures.Last(rec, "latitude");
            lat = SrFixtures.Angle(latS.Replace("(same)", "").Replace("(contrary)", ""));
            string decS = SrFixtures.Last(rec, "dec_total");
            dec = SrFixtures.Angle(decS);
            if (!SrFixtures.HasHemisphere(decS))
            {
                string sc = (SrFixtures.Last(rec, "same_contrary") ?? "").ToLowerInvariant();
                bool same = sc == "same";
                Assert.That(same || sc == "contrary", "declination name missing");
                dec = Math.Abs(dec) * (same == (lat >= 0) ? 1 : -1);
            }

            string lhaS = SrFixtures.Last(rec, "lha");
            if (lhaS != null)
            {
                lha = SrFixtures.Angle(lhaS);
            }
            else
            {
                string t = SrFixtures.Last(rec, "t");
                lha = t.Contains("E") ? 360.0 - Math.Abs(SrFixtures.Angle(t)) : Math.Abs(SrFixtures.Angle(t));
            }
        }

        [Test]
        public void BowditchPub229Reductions()
        {
            var all = SrFixtures.Bowditch();
            double worstHc = 0, worstZ = 0, worstP = 0;
            foreach (object[] c in BowditchPub229Cases)
            {
                string id = (string)c[0];
                double tolHc = (double)c[1];
                var rec = all[id];
                BowditchInputs(rec, out double lat, out double dec, out double lha);
                SightReduction.HcZn(lat, dec, lha, out double hc, out double zn);
                double hcPrinted = SrFixtures.Angle(SrFixtures.Last(rec, "hc"));
                double eHc = Math.Abs(hc - hcPrinted) * 60.0;
                worstHc = Math.Max(worstHc, eHc);
                Assert.That(eHc, Is.LessThanOrEqualTo(tolHc), id + " Hc");

                string znS = SrFixtures.Last(rec, "zn");
                if (znS != null)
                {
                    double znPrinted = SrFixtures.Angle(znS);
                    double zTol = Pub229ZDeg, znOurs = zn;
                    if ((string)c[2] == "whole")
                    {
                        SightReduction.HcZn(lat, Math.Sign(dec) * Math.Floor(Math.Abs(dec)), lha, out _, out znOurs);
                        zTol = 0.05;
                    }

                    double eZ = Math.Abs(SrFixtures.AngDiff(znOurs, znPrinted));
                    worstZ = Math.Max(worstZ, eZ);
                    Assert.That(eZ, Is.LessThanOrEqualTo(zTol + 1e-9), id + " Zn");
                }

                string ho = SrFixtures.Last(rec, "ho"), icpt = SrFixtures.Last(rec, "intercept");
                if (ho != null && icpt != null)
                {
                    double hoDeg = SrFixtures.Angle(ho);
                    string dir = (SrFixtures.Last(rec, "intercept_dir") ?? "").ToUpperInvariant();
                    double pPrinted = SrFixtures.Num(icpt);
                    double pOurs = SightReduction.InterceptNm(hoDeg, hc);
                    double pFromPrintedHc = SightReduction.InterceptNm(hoDeg, hcPrinted);
                    if (dir.StartsWith("A")) pPrinted = -pPrinted;
                    else if (dir.Length == 0) { pOurs = Math.Abs(pOurs); pFromPrintedHc = Math.Abs(pFromPrintedHc); }
                    Assert.That(pFromPrintedHc, Is.EqualTo(pPrinted).Within(1e-9), id + " printed intercept vs printed Ho - Hc");
                    double eP = Math.Abs(pOurs - pPrinted);
                    worstP = Math.Max(worstP, eP);
                    Assert.That(eP, Is.LessThanOrEqualTo(tolHc), id + " intercept");
                }
            }

            Console.WriteLine("Bowditch Pub. 229 reductions (" + BowditchPub229Cases.Length + "): worst Hc "
                + SrFixtures.F(worstHc, 3) + "' (bound 0.19' linear, 0.31' with DSD), worst Zn " + SrFixtures.F(worstZ, 3)
                + " deg (bound 0.2 interpolated, 0.05 tabular), worst intercept " + SrFixtures.F(worstP, 3) + " nm");
        }

        [Test]
        public void BowditchKnownInconsistentTabularAltitudes()
        {
            // Bowditch 2024 vol 1 Table 2010b prints ht equal to the sextant altitude for Canopus and Procyon, so
            // ht + correction does not give the printed Hc. The printed Hc (and the intercept built on it) agrees with
            // the rigorous value; the inconsistency is in the printed ht. Kept as documented source errors.
            var all = SrFixtures.Bowditch();
            foreach (string id in new[] { "2024v1_2010_fix_canopus", "2024v1_2010_fix_procyon" })
            {
                var rec = all[id];
                BowditchInputs(rec, out double lat, out double dec, out double lha);
                SightReduction.HcZn(lat, dec, lha, out double hc, out _);
                double ht = SrFixtures.Angle(SrFixtures.Last(rec, "tab_hc"));
                double corr = SrFixtures.Num(SrFixtures.Last(rec, "hc_corr_total")) / 60.0;
                double hcPrinted = SrFixtures.Angle(SrFixtures.Last(rec, "hc"));
                Assert.That(SrFixtures.Last(rec, "tab_hc"), Is.EqualTo(SrFixtures.Last(rec, "hs")), id + ": ht printed equals hs");
                Assert.That(Math.Abs(ht + corr - hcPrinted) * 60.0, Is.GreaterThan(1.0), id + ": ht + corr != Hc");
                Assert.That(Math.Abs(hc - hcPrinted) * 60.0, Is.LessThanOrEqualTo(Pub229LinearHcArcmin), id + ": printed Hc is right");
                Console.WriteLine(id + ": ht + corr - printed Hc = " + SrFixtures.F((ht + corr - hcPrinted) * 60, 1)
                    + "', ours - printed Hc = " + SrFixtures.F((hc - hcPrinted) * 60, 2) + "'");
            }
        }

        static readonly string[] BowditchFormulaHc =
        {
            "2024v2_705_ex1", "2024v2_705_ex2", "2024v2_705_ex3", "2024v2_705_ex4",
            "2024v2_705_ex5_natural", "2024v2_705_ex5_log", "2024v2_705_ex6_natural",
            "2024v2_705_ex7_natural", "2024v2_705_ex7_log", "2024v2_705_ex8_natural", "2024v2_705_ex8_log",
        };

        [Test]
        public void BowditchFormulaAltitudesAndAzimuths()
        {
            var all = SrFixtures.Bowditch();
            double worstHc = 0, worstLog = 0, worstZ = 0;
            foreach (string id in BowditchFormulaHc)
            {
                var rec = all[id];
                BowditchInputs(rec, out double lat, out double dec, out double lha);
                SightReduction.HcZn(lat, dec, lha, out double hc, out _);
                double e = Math.Abs(hc - SrFixtures.Angle(SrFixtures.Last(rec, "hc"))) * 60.0;
                double tol = ContractArcmin;
                if (id.EndsWith("_log"))
                {
                    // Five-place logarithms (Bowditch Tables 1 and 3): sin h = A + B with A from two logs and B from
                    // three, each log rounded to 0.5e-5 (relative error 0.5e-5 ln 10 = 1.15e-5), and A and B read back
                    // as five-place naturals (0.5e-5 each). |d sin h| <= 1.15e-5 (2|A| + 3|B|) + 1e-5, so
                    // |dh| <= that / cos h, plus 0.05' for rounding the printed h.
                    double a = Angles.Sind(lat) * Angles.Sind(dec), b = Angles.Cosd(lat) * Angles.Cosd(dec) * Angles.Cosd(lha);
                    double dSin = 0.5e-5 * Math.Log(10.0) * (2.0 * Math.Abs(a) + 3.0 * Math.Abs(b)) + 1e-5;
                    tol = Math.Max(ContractArcmin, dSin / Angles.Cosd(hc) * Angles.RadToDeg * 60.0 + 0.05);
                    worstLog = Math.Max(worstLog, e);
                }
                else
                {
                    worstHc = Math.Max(worstHc, e);
                }

                Assert.That(e, Is.LessThanOrEqualTo(tol), id + " (bound " + SrFixtures.F(tol, 3) + "')");
            }

            {
                var rec = all["2024v2_805_ex_kochab"];
                BowditchInputs(rec, out double lat, out double dec, out double lha);
                SightReduction.HcZn(lat, dec, lha, out double hc, out double zn);
                double e = Math.Abs(hc - SrFixtures.Angle(SrFixtures.Last(rec, "hc_formula"))) * 60.0;
                worstHc = Math.Max(worstHc, e);
                Assert.That(e, Is.LessThanOrEqualTo(ContractArcmin), "805 by formula Hc");
                double ez = Math.Abs(SrFixtures.AngDiff(zn, SrFixtures.Angle(SrFixtures.Last(rec, "zn_formula"))));
                worstZ = Math.Max(worstZ, ez);
                Assert.That(ez, Is.LessThanOrEqualTo(0.05 + 1e-9), "805 by formula Zn");
            }

            // Azimuth by formula, printed to 0.1 deg.
            foreach (string id in new[] { "2024v2_707_ex1", "2024v2_707_ex2", "2024v2_709_ex" })
            {
                var rec = all[id];
                BowditchInputs(rec, out double lat, out double dec, out double lha);
                SightReduction.HcZn(lat, dec, lha, out _, out double zn);
                double e = Math.Abs(SrFixtures.AngDiff(zn, SrFixtures.Angle(SrFixtures.Last(rec, "zn"))));
                worstZ = Math.Max(worstZ, e);
                Assert.That(e, Is.LessThanOrEqualTo(0.05 + 1e-9), id);
            }

            // Azimuth by Pub. 229 triple interpolation (compass error examples).
            foreach (string id in new[] { "2024v1_2016_ex1_azimuth_same", "2024v1_2016_ex2_azimuth_contrary" })
            {
                var rec = all[id];
                double lat = SrFixtures.Angle(SrFixtures.Last(rec, "dr_lat"));
                double dec = SrFixtures.Angle(SrFixtures.Last(rec, "dec_total"));
                double lha = SrFixtures.Angle(SrFixtures.Last(rec, "lha"));
                SightReduction.HcZn(lat, dec, lha, out _, out double zn);
                double e = Math.Abs(SrFixtures.AngDiff(zn, SrFixtures.Angle(SrFixtures.Last(rec, "zn"))));
                worstZ = Math.Max(worstZ, e);
                Assert.That(e, Is.LessThanOrEqualTo(Pub229ZDeg), id);
            }

            // Intercept labelling: p = Ho - Hc, toward when positive.
            foreach (string id in new[] { "2024v2_803_ex_away", "2024v2_803_ex_toward" })
            {
                var rec = all[id];
                double p = SightReduction.InterceptNm(SrFixtures.Angle(SrFixtures.Last(rec, "ho")), SrFixtures.Angle(SrFixtures.Last(rec, "hc")));
                double printed = SrFixtures.Num(SrFixtures.Last(rec, "intercept"));
                if (SrFixtures.Last(rec, "intercept_dir").StartsWith("A")) printed = -printed;
                Assert.That(p, Is.EqualTo(printed).Within(1e-9), id);
            }

            Console.WriteLine("Bowditch by formula: worst Hc " + SrFixtures.F(worstHc, 3) + "' natural functions (bound 0.1'), "
                + SrFixtures.F(worstLog, 3) + "' five-place logarithms (bound per case, five-place rounding), worst Zn "
                + SrFixtures.F(worstZ, 3) + " deg (bound 0.05 formula, 0.2 Pub. 229)");
        }

        [Test]
        public void BowditchKnownErratumLogSolutionCaseII()
        {
            // Bowditch 2024 vol 2 art. 705 example 6: the logarithmic solution (2) prints h = 53 27.0', the Case I
            // value, while the natural solution of the same problem prints 24 59.0' (fixture note: sin h 0.42234
            // matches the natural solution's 0.42235). Ours agrees with the natural solution.
            var all = SrFixtures.Bowditch();
            var rec = all["2024v2_705_ex6_log"];
            BowditchInputs(rec, out double lat, out double dec, out double lha);
            SightReduction.HcZn(lat, dec, lha, out double hc, out _);
            double logH = SrFixtures.Angle(SrFixtures.Last(rec, "hc"));
            double natH = SrFixtures.Angle(SrFixtures.Last(all["2024v2_705_ex6_natural"], "hc"));
            double case1 = SrFixtures.Angle(SrFixtures.Last(all["2024v2_705_ex5_log"], "hc"));
            Assert.That(Math.Abs(hc - logH), Is.GreaterThan(20.0));
            Assert.That(logH, Is.EqualTo(case1));
            Assert.That(Math.Abs(hc - natH) * 60.0, Is.LessThanOrEqualTo(ContractArcmin));
        }
    }
}
