using System;
using System.Collections.Generic;
using System.Globalization;
using NUnit.Framework;

namespace Landfall.Core.Tests
{
    /// <summary>Least-squares fix: the Almanac's worked example, Bowditch's four-star fix, and self-consistency properties.</summary>
    public class PositionFixTests
    {
        static readonly string[] Bodies = { "regulus", "antares", "kochab" };

        static Dictionary<string, string> S12()
        {
            var d = new Dictionary<string, string>();
            foreach (string[] row in Tsv.ReadRows(FixturePath.Of("almanac_procedure_examples.tsv")))
                if (row[0] == "s12_fix") d[row[3]] = row[4];
            return d;
        }

        static double Hours(string hms) => SrFixtures.Hours(hms);

        static Sight[] AlmanacSights(Dictionary<string, string> ex, out double fixUt)
        {
            fixUt = Hours(ex["time_of_fix_ut"]) / 24.0;
            var s = new Sight[3];
            for (int i = 0; i < 3; i++)
            {
                string b = "iter1." + Bodies[i] + ".";
                s[i] = new Sight(Hours(ex[b + "time_ut"]) / 24.0, SrFixtures.Num(ex[b + "GHA"]),
                    SrFixtures.Num(ex[b + "Dec"]), SrFixtures.Num(ex[b + "Ho"]));
            }

            return s;
        }

        static double worstUnits;

        static void Printed(Dictionary<string, string> ex, string key, double ours, double unitsAllowed)
        {
            string p = ex[key];
            double unit = Math.Pow(10.0, -SrFixtures.Decimals(p));
            double err = Math.Abs(ours - SrFixtures.Num(p));
            worstUnits = Math.Max(worstUnits, err / unit);
            Assert.That(err, Is.LessThanOrEqualTo(unitsAllowed * unit + 1e-12),
                key + ": ours " + ours.ToString("F6", CultureInfo.InvariantCulture) + " printed " + p);
        }

        static void CheckIteration(Dictionary<string, string> ex, Sight[] sights, double fixUt, string it, double units)
        {
            double lf = SrFixtures.Num(ex["LF_" + it + "_deg"]), bf = SrFixtures.Num(ex["BF_" + it + "_deg"]);
            double course = SrFixtures.Num(ex["course_deg"]), speed = SrFixtures.Num(ex["speed_kn"]);
            var lops = new Lop[3];
            LeastSquaresStep st = PositionFix.Step(sights, 3, bf, lf, course, speed, fixUt, lops);
            for (int i = 0; i < 3; i++)
            {
                string b = it + "." + Bodies[i] + ".";
                Printed(ex, b + "Long", lops[i].ApLonDeg, units);
                Printed(ex, b + "Lat", lops[i].ApLatDeg, units);
                Printed(ex, b + "Z", lops[i].ZnDeg, units);
                Printed(ex, b + "Hc", lops[i].HcDeg, units);
                Printed(ex, b + "p", lops[i].InterceptNm / 60.0, units);
            }

            Printed(ex, it + ".A", st.A, units);
            Printed(ex, it + ".B", st.B, units);
            Printed(ex, it + ".C", st.C, units);
            Printed(ex, it + ".D", st.D, units);
            Printed(ex, it + ".E", st.E, units);
            Printed(ex, it + ".G", st.G, units);
            Printed(ex, it + ".dL", st.DLonDeg, units);
            Printed(ex, it + ".dB", st.DLatDeg, units);
            Printed(ex, it + ".LI", st.LonIDeg, units);
            Printed(ex, it + ".BI", st.LatIDeg, units);
            Printed(ex, it + ".d_nm", st.DistanceNm, 0.5);
        }

        [Test]
        public void AlmanacExampleFirstIteration()
        {
            var ex = S12();
            Sight[] s = AlmanacSights(ex, out double fixUt);
            worstUnits = 0;
            for (int i = 0; i < 3; i++)
            {
                string b = "iter1." + Bodies[i] + ".";
                double h = Hours(ex[b + "time_ut"]);
                Printed(ex, b + "x", h - Math.Floor(h), 0.5);
                Printed(ex, b + "t", (s[i].Ut - fixUt) * 24.0, 0.5);
                Printed(ex, b + "GHA", Angles.Norm360(SrFixtures.Num(ex[b + "GHA_Aries"]) + SrFixtures.Num(ex[b + "SHA"])), 0.5);
            }

            // Iteration 1 from the printed L_F, B_F: every intermediate to half a unit of its last printed digit.
            CheckIteration(ex, s, fixUt, "iter1", 0.5);
            Console.WriteLine("Almanac fix example, iteration 1: worst " + SrFixtures.F(worstUnits, 3) + " units of the last printed digit (bound 0.5)");
        }

        [Test]
        public void AlmanacExampleSecondIterationAndConvergence()
        {
            // Iteration 2 starts from the printed (rounded) L_F, B_F. Its p, D, E, dL, dB are of order 1e-4 deg, the
            // size of the rounding of the printed inputs Ho, GHA, Dec (0.00005 deg each, which the Almanac carried at
            // full precision, section 3), so the bound is one unit of the last printed digit.
            var ex = S12();
            Sight[] s = AlmanacSights(ex, out double fixUt);
            worstUnits = 0;
            CheckIteration(ex, s, fixUt, "iter2", 1.0);
            double it2 = worstUnits;

            FixResult r = PositionFix.LeastSquares(s, 3, SrFixtures.Num(ex["BF_iter1_deg"]), SrFixtures.Num(ex["LF_iter1_deg"]),
                SrFixtures.Num(ex["course_deg"]), SrFixtures.Num(ex["speed_kn"]), fixUt);
            Assert.That(r.Converged, Is.True);
            Assert.That(r.LastShiftNm, Is.LessThan(PositionFix.ConvergedBelowNm));
            worstUnits = 0;
            Printed(ex, "iter2.LI", r.LonDeg, 1.0);
            Printed(ex, "iter2.BI", r.LatDeg, 1.0);
            Console.WriteLine("Almanac fix example, iteration 2: worst " + SrFixtures.F(it2, 3) + " units (bound 1). Converged fix "
                + SrFixtures.F(r.LatDeg, 5) + ", " + SrFixtures.F(r.LonDeg, 5) + " after " + r.Iterations + " passes vs printed "
                + ex["iter2.BI"] + ", " + ex["iter2.LI"] + ": worst " + SrFixtures.F(worstUnits, 3) + " units; residual RMS "
                + SrFixtures.F(r.ResidualRmsNm, 3) + " nm");
        }

        [Test]
        public void BowditchFourStarRunningFix()
        {
            // Bowditch 2024 vol 1 art. 2010: four stars reduced from Table 2010b, run to the 1742 DR time on course
            // 315, 20 kn. The text answer (40 42'S, 128 13.5'E, "1724 fix") disagrees with Figure 2010's plotted
            // "1742 R. Fix" label (40 47'S, 128 13'E). Our fix agrees with the figure to the label's whole-minute
            // rounding; the text latitude is a known source inconsistency, kept here with the evidence.
            var all = SrFixtures.Bowditch();
            var meta = all["2024v1_2010_fix_meta"];
            string[] ids = { "2024v1_2010_fix_spica", "2024v1_2010_fix_regulus", "2024v1_2010_fix_procyon", "2024v1_2010_fix_canopus" };
            var sights = new Sight[4];
            for (int i = 0; i < 4; i++)
            {
                var rec = all[ids[i]];
                sights[i] = new Sight(SrFixtures.Hours(SrFixtures.Last(rec, "time_ut")) / 24.0,
                    SrFixtures.Angle(SrFixtures.Last(rec, "gha_total")), SrFixtures.Angle(SrFixtures.Last(rec, "dec_total")),
                    SrFixtures.Angle(SrFixtures.Last(rec, "ho")));
            }

            double drLat = SrFixtures.Angle(SrFixtures.Last(meta, "dr_lat")), drLon = SrFixtures.Angle(SrFixtures.Last(meta, "dr_lon"));
            double zt = SrFixtures.Num(SrFixtures.Last(meta, "zone_time"));
            double zoneDescription = -Math.Round(drLon / 15.0); // 128 E: zone -9
            double fixUt = (Math.Floor(zt / 100) + (zt % 100) / 60.0 + zoneDescription) / 24.0;
            FixResult r = PositionFix.LeastSquares(sights, 4, drLat, drLon,
                SrFixtures.Num(SrFixtures.Last(meta, "course")), SrFixtures.Num(SrFixtures.Last(meta, "speed")), fixUt);
            Assert.That(r.Converged, Is.True);

            double figLat = SrFixtures.Angle(SrFixtures.Last(meta, "fig_fix_lat")), figLon = SrFixtures.Angle(SrFixtures.Last(meta, "fig_fix_lon"));
            double txtLat = SrFixtures.Angle(SrFixtures.Last(meta, "fix_lat")), txtLon = SrFixtures.Angle(SrFixtures.Last(meta, "fix_lon"));
            double dLatFig = (r.LatDeg - figLat) * 60.0, dLonFig = (r.LonDeg - figLon) * 60.0;
            Console.WriteLine("Bowditch 2010 fix: ours " + SrFixtures.F(r.LatDeg, 4) + ", " + SrFixtures.F(r.LonDeg, 4)
                + "; minus figure label: dLat " + SrFixtures.F(dLatFig, 2) + "', dLon " + SrFixtures.F(dLonFig, 2)
                + "'; minus text answer: dLat " + SrFixtures.F((r.LatDeg - txtLat) * 60, 2) + "', dLon "
                + SrFixtures.F((r.LonDeg - txtLon) * 60, 2) + "'; residual RMS " + SrFixtures.F(r.ResidualRmsNm, 2) + " nm");
            Assert.That(Math.Abs(dLatFig), Is.LessThanOrEqualTo(0.5)); // label printed to whole minutes
            Assert.That(Math.Abs(dLonFig), Is.LessThanOrEqualTo(0.5));
            Assert.That(Math.Abs(r.LatDeg - txtLat) * 60.0, Is.GreaterThan(3.0)); // known inconsistency of the text answer
        }

        // ---------------- Self-consistency properties (Ho generated by HcZn itself) ----------------

        static double DistanceNm(double lat1, double lon1, double lat2, double lon2)
        {
            Vec3d a = EqualAltitudeCircle.ToVector(lat1, lon1), b = EqualAltitudeCircle.ToVector(lat2, lon2);
            return Math.Atan2(Vec3d.Cross(a, b).Length, Vec3d.Dot(a, b)) * Angles.RadToDeg * 60.0;
        }

        static Sight Synthetic(double lat, double lon, double ut, double gha, double dec)
        {
            SightReduction.HcZn(lat, dec, SightReduction.Lha(gha, lon), out double hc, out _);
            return new Sight(ut, gha, dec, hc);
        }

        static Sight[] StarsAround(double lat, double lon, params double[] azAlt)
        {
            // Place each body at (azimuth, altitude) from the true position by moving its GP along that bearing.
            var s = new Sight[azAlt.Length / 2];
            for (int i = 0; i < s.Length; i++)
            {
                EqualAltitudeCircle.Destination(lat, lon, azAlt[2 * i], 90.0 - azAlt[2 * i + 1], out double gpLat, out double gpLon);
                s[i] = Synthetic(lat, lon, 0.0, Angles.Norm360(-gpLon), gpLat);
            }

            return s;
        }

        [TestCase(41.5, -70.2, 3)]
        [TestCase(-33.9, 151.2, 3)]
        [TestCase(80.0, 15.0, 3)]
        [TestCase(-78.0, 166.0, 3)]
        [TestCase(10.0, 179.9, 3)]
        [TestCase(-5.0, -179.95, 3)]
        [TestCase(41.5, -70.2, 2)]
        [TestCase(80.0, 179.8, 2)]
        [TestCase(0.0, 0.0, 6)]
        public void SelfConsistencyRecoversPositionFrom60NmOff(double lat, double lon, int n)
        {
            double[] azAlt = { 20, 35, 140, 50, 255, 28, 330, 62, 95, 18, 200, 72 };
            Array.Resize(ref azAlt, 2 * n);
            if (n == 2) { azAlt[2] = 110; azAlt[3] = 40; }
            Sight[] s = StarsAround(lat, lon, azAlt);
            Sailings.AdvanceGreatCircle(lat, lon, 225.0, 60.0, out double lat0, out double lon0);
            FixResult r = PositionFix.LeastSquares(s, s.Length, lat0, lon0);
            double err = DistanceNm(r.LatDeg, r.LonDeg, lat, lon);
            Console.WriteLine("self-consistency " + lat + ", " + lon + " (" + n + " sights): error " + err.ToString("E2", CultureInfo.InvariantCulture)
                + " nm after " + r.Iterations + " passes, conditioning " + SrFixtures.F(r.Conditioning, 3));
            Assert.That(r.Converged, Is.True);
            Assert.That(r.IllConditioned, Is.False);
            Assert.That(err, Is.LessThan(0.001));
            Assert.That(r.ResidualRmsNm, Is.LessThan(0.001));
            Assert.That(r.LonDeg, Is.GreaterThan(-180.0).And.LessThanOrEqualTo(180.0));
        }

        [Test]
        public void SelfConsistencyRunningFix()
        {
            // Vessel on 070 at 12 kn; sights at -3 h, -1 h and the fix time; each Ho generated at the position the
            // Almanac's section 10 dead reckoning gives for that time from the true fix.
            double lat = 37.0, lon = -20.0, course = 70.0, speed = 12.0, fixUt = 9000.5;
            double[] hours = { -3.0, -1.0, 0.0 };
            double[] gha = { 40.0, 300.0, 10.0 }, dec = { 15.0, 50.0, -20.0 };
            var s = new Sight[3];
            for (int i = 0; i < 3; i++)
            {
                PositionFix.PositionAtObservation(lat, lon, course, speed, hours[i], out double la, out double lo);
                s[i] = Synthetic(la, lo, fixUt + hours[i] / 24.0, gha[i], dec[i]);
            }

            FixResult r = PositionFix.LeastSquares(s, 3, lat + 0.7, lon - 0.8, course, speed, fixUt);
            double err = DistanceNm(r.LatDeg, r.LonDeg, lat, lon);
            Console.WriteLine("self-consistency running fix: error " + err.ToString("E2", CultureInfo.InvariantCulture) + " nm, " + r.Iterations + " passes");
            Assert.That(r.Converged, Is.True);
            Assert.That(err, Is.LessThan(0.001));
        }

        [Test]
        public void ParallelAndSingleLopsReportIllConditioning()
        {
            double lat = 20.0, lon = 40.0;
            // Two bodies on (nearly) the same azimuth.
            foreach (double dAz in new[] { 0.0, 0.01, 180.0 })
            {
                Sight[] s = StarsAround(lat, lon, 100.0, 30.0, 100.0 + dAz, 60.0);
                FixResult r = PositionFix.LeastSquares(s, 2, lat + 0.5, lon + 0.5);
                Assert.That(r.IllConditioned, Is.True, "dAz " + dAz);
                Assert.That(double.IsNaN(r.LatDeg) || double.IsNaN(r.LonDeg), Is.False);
                Assert.That(r.ResidualRmsNm, Is.LessThan(0.001), "the fix lies on the common line");
            }

            Sight[] one = StarsAround(lat, lon, 45.0, 40.0);
            FixResult r1 = PositionFix.LeastSquares(one, 1, lat + 0.5, lon);
            Assert.That(r1.IllConditioned, Is.True);
            Assert.That(r1.ResidualRmsNm, Is.LessThan(0.001));

            FixResult r0 = PositionFix.LeastSquares(one, 0, lat, lon);
            Assert.That(r0.IllConditioned, Is.True);
            Assert.That(r0.LatDeg, Is.EqualTo(lat));
        }

        [Test]
        public void LopGeometry()
        {
            Sight s = StarsAround(30.0, -40.0, 70.0, 45.0)[0];
            Lop lop = PositionFix.ComputeLop(s, 30.3, -40.2);
            // The foot point is p from the AP along Zn and lies on the circle of equal altitude.
            Assert.That(DistanceNm(lop.ApLatDeg, lop.ApLonDeg, lop.FootLatDeg, lop.FootLonDeg), Is.EqualTo(Math.Abs(lop.InterceptNm)).Within(1e-9));
            SightReduction.HcZn(lop.FootLatDeg, s.DecDeg, SightReduction.Lha(s.GhaDeg, lop.FootLonDeg), out double hcFoot, out _);
            Assert.That(hcFoot, Is.EqualTo(s.HoDeg).Within(1e-9));

            // The drawn segment crosses the azimuth line at right angles at the foot.
            lop.EndPoints(10.0, out double la1, out double lo1, out double la2, out double lo2);
            Vec3d f = EqualAltitudeCircle.ToVector(lop.FootLatDeg, lop.FootLonDeg);
            Vec3d ap = EqualAltitudeCircle.ToVector(lop.ApLatDeg, lop.ApLonDeg);
            Vec3d e1 = EqualAltitudeCircle.ToVector(la1, lo1), e2 = EqualAltitudeCircle.ToVector(la2, lo2);
            Vec3d azNormal = Vec3d.Cross(ap, f).Normalized;
            Assert.That(Vec3d.Dot(e1 - f, azNormal) * Vec3d.Dot(e2 - f, azNormal), Is.LessThan(0.0));
            Assert.That(Math.Abs(Vec3d.Dot(Vec3d.Cross(f, e1).Normalized, Vec3d.Cross(ap, f).Normalized)), Is.LessThan(1e-9));
            Assert.That(DistanceNm(lop.FootLatDeg, lop.FootLonDeg, la1, lo1), Is.EqualTo(10.0).Within(1e-9));
            Assert.That(DistanceNm(lop.FootLatDeg, lop.FootLonDeg, la2, lo2), Is.EqualTo(10.0).Within(1e-9));

            // With p = 0 the ends bear Zn - 90 and Zn + 90 from the AP.
            Lop onLine = PositionFix.ComputeLop(s, 30.0, -40.0);
            Assert.That(onLine.InterceptNm, Is.EqualTo(0.0).Within(1e-9));
            onLine.EndPoints(5.0, out la1, out lo1, out la2, out lo2);
            Assert.That(Bearing(30.0, -40.0, la1, lo1), Is.EqualTo(Angles.Norm360(onLine.ZnDeg - 90.0)).Within(1e-6));
            Assert.That(Bearing(30.0, -40.0, la2, lo2), Is.EqualTo(Angles.Norm360(onLine.ZnDeg + 90.0)).Within(1e-6));
        }

        static double Bearing(double lat1, double lon1, double lat2, double lon2)
        {
            // Initial great-circle bearing; equals the azimuth of a "body" whose GP is the second point.
            SightReduction.HcZn(lat1, lat2, SightReduction.Lha(-lon2, lon1), out _, out double zn);
            return zn;
        }

        [Test]
        public void SailingsRhumbAndGreatCircle()
        {
            // Meridian and equator runs are exact for both methods.
            Sailings.Advance(10.0, 20.0, 0.0, 60.0, out double la, out double lo);
            Assert.That(la, Is.EqualTo(11.0).Within(1e-12));
            Assert.That(lo, Is.EqualTo(20.0).Within(1e-12));
            Sailings.Advance(0.0, 179.5, 90.0, 60.0, out la, out lo);
            Assert.That(la, Is.EqualTo(0.0).Within(1e-12));
            Assert.That(lo, Is.EqualTo(-179.5).Within(1e-12));
            Sailings.AdvanceGreatCircle(0.0, 179.5, 90.0, 60.0, out la, out lo);
            Assert.That(lo, Is.EqualTo(-179.5).Within(1e-9));

            // Due east on a parallel: departure / cos(lat).
            Sailings.Advance(60.0, 0.0, 90.0, 30.0, out la, out lo);
            Assert.That(la, Is.EqualTo(60.0).Within(1e-12));
            Assert.That(lo, Is.EqualTo(1.0).Within(1e-12));

            // A rhumb line keeps its course: going back on the reciprocal returns to the start.
            Sailings.Advance(32.0, -15.0, 325.0, 300.0, out la, out lo);
            Sailings.Advance(la, lo, 145.0, 300.0, out double la2, out double lo2);
            Assert.That(DistanceNm(la2, lo2, 32.0, -15.0), Is.LessThan(1e-9));

            // Short run: rhumb line, great circle and the Almanac's section 10 formula agree.
            Sailings.Advance(32.0, -15.0, 325.0, 7.0, out la, out lo);
            Sailings.AdvanceGreatCircle(32.0, -15.0, 325.0, 7.0, out double gla, out double glo);
            PositionFix.PositionAtObservation(32.0, -15.0, 325.0, 20.0, 0.35, out double ala, out double alo);
            Assert.That(DistanceNm(la, lo, gla, glo), Is.LessThan(0.01));
            Assert.That(DistanceNm(la, lo, ala, alo), Is.LessThan(0.01));
        }
    }
}
