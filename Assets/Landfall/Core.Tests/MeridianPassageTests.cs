using System;
using System.Collections.Generic;
using System.Globalization;
using NUnit.Framework;

namespace Landfall.Core.Tests
{
    /// <summary>
    /// Meridian passage: latitude by meridian altitude and time of local apparent noon against Bowditch's worked
    /// examples (2002 ch. 18 and 20; 2024 Vol. I arts. 2012-2013, Vol. II arts. 716-717), the printed "Mer. Pass." and
    /// equation of time of the 1994/1995 daily pages reproduced in Bowditch, and transit self-consistency.
    /// </summary>
    public class MeridianPassageTests
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>Latitude from printed Ho and Dec: sight-reduction arithmetic, the contract's 0.1′.</summary>
        const double LatitudeArithmeticTolArcmin = 0.1;

        /// <summary>Latitude with our own Sun declination: full pipeline, the contract's 1.0′.</summary>
        const double LatitudePipelineTolArcmin = 1.0;

        /// <summary>
        /// Time of LAN worked from the Almanac's GHA (2024 examples, Greenwich examples from the equation of time): the
        /// source finds the second at which hourly GHA + increment equals the longitude. Its error budget: hourly GHA
        /// printed to 0.1′ (±0.05′) and the Almanac's adjustment of the Sun's tabulated GHA for v (Explanation sec. 6,
        /// not given; of order 0.1′), our ephemeris (≤ 0.1′), at 0.25′ per second of time, plus ±0.5 s for choosing a
        /// whole second: about 1.5 s. Bound 2 s.
        /// </summary>
        const double LanFromGhaTolSeconds = 2.0;

        /// <summary>
        /// Time of LAN worked from "Mer. Pass." printed to the minute (2002 example, estimates): ±30 s of rounding plus
        /// 1 s. Bound 31 s.
        /// </summary>
        const double LanFromMerPassTolSeconds = 31.0;

        /// <summary>Longitude from the time of LAN with our Sun GHA: pipeline, 1.0′.</summary>
        const double LongitudeTolArcmin = 1.0;

        // ------------------------------------------------------------------ latitude by meridian altitude

        sealed class LatCase
        {
            public string Id;
            public double Ho, Dec, Latitude; // degrees, as printed
            public bool BearsSouth, Lower;
            public override string ToString() => Id;
        }

        static List<LatCase> latCases;

        static List<LatCase> LatCases()
        {
            if (latCases != null) return latCases;
            var list = new List<LatCase>();
            var s = FixtureText.SightRows();
            foreach (string id in new[]
            {
                "2024v1_2012_ex1_lat_meridian", "2024v1_2012_ex2_lat_meridian", "2024v1_2012_ex3_lat_meridian",
                "2024v1_2012_ex4_lat_meridian", "2024v1_2012_ex5_lat_meridian",
                "2024v2_716_ex1", "2024v2_716_ex2", "2024v2_716_ex3", "2024v2_716_ex4", "2024v2_716_ex5",
            })
            {
                Dictionary<string, string> d = s[id];
                string bearing = FixtureText.Note(id, "body"); // "text; bearing south" / "text; bearing north"
                if (!bearing.Contains("bearing south") && !bearing.Contains("bearing north")) throw new FormatException(id + ": " + bearing);
                list.Add(new LatCase
                {
                    Id = id, Ho = FixtureText.SignedDeg(d["ho"]), Dec = FixtureText.SignedDeg(d["dec_total"]),
                    Latitude = FixtureText.SignedDeg(d["latitude"]), BearsSouth = bearing.Contains("bearing south"),
                });
            }
            foreach (string id in new[] { "2024v1_2012_ex6_lat_lower_transit", "2024v2_716_ex6" })
            {
                Dictionary<string, string> d = s[id];
                list.Add(new LatCase
                {
                    Id = id, Ho = FixtureText.SignedDeg(d["ho"]), Dec = FixtureText.SignedDeg(d["dec_total"]),
                    Latitude = FixtureText.SignedDeg(d["latitude"]), Lower = true,
                });
            }
            // 2002 art. 2010: zenith distance printed with its name (N = observer north of the body, i.e. body bears
            // south); Ho = 90° − z.
            foreach (string id in new[] { "2002_2010_zd_rule_ex1", "2002_2010_zd_rule_ex2", "2002_2010_lan_sun" })
            {
                Dictionary<string, string> d = s[id];
                string z = d["zenith_distance"].Trim();
                list.Add(new LatCase
                {
                    Id = id, Ho = 90.0 - Math.Abs(FixtureText.SignedDeg(z)), Dec = FixtureText.SignedDeg(d["dec_total"]),
                    Latitude = FixtureText.SignedDeg(d["latitude"]), BearsSouth = z.StartsWith("N"),
                });
            }
            // Ex-meridian examples: the last step (Ho reduced to the meridian, Dec → latitude). The Sun bears north at
            // noon because the DR latitude (12°36.3′ N) is south of its declination (22°17.9′ N).
            foreach (string[] k in new[] { new[] { "2024v1_2012_ex7_ex_meridian", "ho_meridian" }, new[] { "2024v2_716_ex7_ex_meridian", "ho_reduced" } })
            {
                Dictionary<string, string> d = s[k[0]];
                double dec = FixtureText.SignedDeg(d["dec_total"]);
                list.Add(new LatCase
                {
                    Id = k[0], Ho = FixtureText.SignedDeg(d[k[1]]), Dec = dec,
                    Latitude = FixtureText.SignedDeg(d["latitude"]), BearsSouth = FixtureText.SignedDeg(d["dr_lat"]) > dec,
                });
            }
            return latCases = list;
        }

        static IEnumerable<object> AllLatCases()
        {
            foreach (LatCase c in LatCases()) yield return c;
        }

        static double Latitude(LatCase c, double dec) => c.Lower
            ? MeridianPassage.LatitudeFromLowerTransit(c.Ho, dec)
            : MeridianPassage.LatitudeFromMeridianAltitude(c.Ho, dec, c.BearsSouth);

        [TestCaseSource(nameof(AllLatCases))]
        public void LatitudeFromPrintedHoAndDec(object o)
        {
            var c = (LatCase)o;
            double err = (Latitude(c, c.Dec) - c.Latitude) * 60.0;
            Console.WriteLine(c.Id + ": latitude error " + err.ToString("+0.000;-0.000", Inv) + "'");
            Assert.That(Math.Abs(err), Is.LessThanOrEqualTo(LatitudeArithmeticTolArcmin));
        }

        [Test]
        public void LatitudeFromPrintedHoAndDecSummary()
        {
            double worst = 0.0;
            foreach (LatCase c in LatCases()) worst = Math.Max(worst, Math.Abs(Latitude(c, c.Dec) - c.Latitude) * 60.0);
            Console.WriteLine("Latitude by meridian altitude from printed Ho and Dec: " + LatCases().Count + " cases, worst " + worst.ToString("F3", Inv) + "'");
            Assert.That(LatCases().Count, Is.EqualTo(17));
            Assert.That(worst, Is.LessThanOrEqualTo(LatitudeArithmeticTolArcmin));
        }

        /// <summary>Full pipeline: printed Ho, our Sun declination at the printed UT; 1.0′.</summary>
        [TestCase("2002_2010_lan_sun", "date_ut")]
        [TestCase("2024v1_2012_ex7_ex_meridian", "date")]
        [TestCase("2024v2_716_ex7_ex_meridian", "date")]
        public void LatitudeWithOurSunDeclination(string id, string dateKey)
        {
            Dictionary<string, string> d = FixtureText.SightRows()[id];
            double ut = ParseUt(d[dateKey], d["time_ut"]);
            double dec = Almanac.Body(NavBody.Sun, ut).Dec;
            double printedDec = FixtureText.SignedDeg(d["dec_total"]);
            LatCase c = LatCases().Find(x => x.Id == id);
            double err = (Latitude(c, dec) - c.Latitude) * 60.0;
            Console.WriteLine(id + ": our Sun Dec " + FixtureText.FormatDm(dec) + " (printed " + FixtureText.FormatDm(printedDec)
                + ", diff " + ((dec - printedDec) * 60.0).ToString("+0.00;-0.00", Inv) + "'); latitude error " + err.ToString("+0.00;-0.00", Inv) + "'");
            Assert.That(Math.Abs(err), Is.LessThanOrEqualTo(LatitudePipelineTolArcmin));
        }

        // ------------------------------------------------------------------ time of LAN

        sealed class LanCase
        {
            public string Id;
            public double LonEast, PrintedUt, Tol;
            public double PrintedLonEast = double.NaN; // longitude printed as the GHA at that UT (2024 examples)
            public double GhaHourErrArcmin;            // our Sun GHA at the printed whole hour minus the printed hourly GHA
            public bool Erratum;                       // see KnownInconsistent_2024MovingShipHourlyGha
            public override string ToString() => Id;
        }

        /// <summary>
        /// Bowditch 2024 Vol. I art. 2013 ex. 2 and Vol. II art. 717 ex. 2 (moving ship, May 31, 2024, 112°55′ E and
        /// 112°46′ E) take "4h 240°31.9′" as the Sun's GHA. Our GHA at 04h on May 31 is 2.36′ larger, and the printed
        /// value agrees with ours at 04h on June 1 (within 0.07′): the hourly value comes from the next day's row. The
        /// printed times of LAN (4h26m12s, 4h26m48s) follow from that value and are about 9 s late. Kept: for these
        /// cases the tests assert that the printed time (and longitude) is explained by the printed hourly GHA (ours −
        /// printed + error / 0.25′ per s, within the same 2 s bound), and KnownInconsistent_2024MovingShipHourlyGha
        /// shows the row.
        /// </summary>
        static readonly string[] HourlyGhaErratumIds = { "2024v2_717_ex2_first_estimate", "2024v2_717_ex2_second_estimate", "2024v1_2013_ex2_mer_pass_moving" };

        static List<LanCase> lanCases;

        static List<LanCase> LanCases()
        {
            if (lanCases != null) return lanCases;
            var list = new List<LanCase>();
            var s = FixtureText.SightRows();
            // 2024: UT at which the Sun's GHA (hourly value + increment) equals the west longitude (or 360° − east).
            foreach (string[] k in new[]
            {
                new[] { "2024v2_717_ex1_sun_transit", "longitude", "time_ut", "gha_hour" },
                new[] { "2024v1_2013_ex1_mer_pass", "dr_lon", "time_ut", "gha_hour" },
                new[] { "2024v2_717_ex2_first_estimate", "longitude", "time_ut", "gha_hour" },
                new[] { "2024v2_717_ex2_second_estimate", "longitude", "time_ut", "gha_hour" },
                new[] { "2024v1_2013_ex2_mer_pass_moving", "dr_lon", "time_ut", "gha_hour" },
                new[] { "2024v1_2013_ex2_mer_pass_moving", "dr_lon_2", "time_ut_2", "gha_hour_2" },
            })
            {
                Dictionary<string, string> d = s[k[0]];
                double lon = FixtureText.SignedDeg(d[k[1]]);
                double ut = ParseUt(d["date"], d[k[2]]);
                double hourUt = Math.Floor(ut * 24.0 + 1e-9) / 24.0;
                list.Add(new LanCase
                {
                    Id = k[0] + " " + k[1], LonEast = lon, PrintedUt = ut, Tol = LanFromGhaTolSeconds, PrintedLonEast = lon,
                    GhaHourErrArcmin = Angles.Norm180(Almanac.Body(NavBody.Sun, hourUt).Gha - FixtureText.SignedDeg(d[k[3]])) * 60.0,
                    Erratum = Array.IndexOf(HourlyGhaErratumIds, k[0]) >= 0,
                });
            }
            // 2002 art. 2010: "Mer. Pass." 1156 LMT + longitude in time from the zone meridian; ZT (ZD +10) → UT.
            {
                List<string> lons = FixtureText.Values("2002_2010_lan_sun", "dr_lon");  // [0] at 1056 ZT, [1] at 1156 ZT
                Dictionary<string, string> d = s["2002_2010_lan_sun"];
                double zd = double.Parse(d["zone_description"].Trim().TrimStart('+'), Inv);
                list.Add(new LanCase
                {
                    Id = "2002_2010_lan_sun first estimate", LonEast = FixtureText.SignedDeg(lons[1]),
                    PrintedUt = ParseUt(d["date"], d["time_lan_first_est"]) + zd / 24.0, Tol = LanFromMerPassTolSeconds,
                });
                list.Add(new LanCase
                {
                    // printed "DR Longitude (12-25-32)" 157 25.2 without a name; the vessel is in west longitude
                    Id = "2002_2010_lan_sun second estimate", LonEast = -FixtureText.SignedDeg(d["dr_lon_2"]),
                    PrintedUt = ParseUt(d["date"], d["time_lan_second_est"]) + zd / 24.0, Tol = LanFromMerPassTolSeconds,
                });
            }
            // 2002 art. 1801: Greenwich transit from Mer. Pass. and the equation of time at 12h (printed to 1 s).
            foreach (string id in new[] { "2002_1801_ex1_merpass", "2002_1801_ex2_merpass" })
            {
                Dictionary<string, string> d = s[id];
                list.Add(new LanCase { Id = id, LonEast = 0.0, PrintedUt = ParseUt(d["date"], d["time_lan"]), Tol = 1.0 });
            }
            return lanCases = list;
        }

        static IEnumerable<object> AllLanCases()
        {
            foreach (LanCase c in LanCases()) yield return c;
        }

        /// <summary>Ours − printed time of LAN, s; for the documented erratum cases, with the printed GHA's error removed.</summary>
        static double LanResidualSeconds(LanCase c, out double raw)
        {
            raw = (MeridianPassage.TransitUt(NavBody.Sun, c.PrintedUt, c.LonEast) - c.PrintedUt) * 86400.0;
            return c.Erratum ? raw + c.GhaHourErrArcmin / 0.25 : raw;
        }

        [TestCaseSource(nameof(AllLanCases))]
        public void TimeOfLan(object o)
        {
            var c = (LanCase)o;
            double res = LanResidualSeconds(c, out double raw);
            Console.WriteLine(c.Id + ": ours - printed " + raw.ToString("+0.0;-0.0", Inv) + " s"
                + (c.Erratum ? " (printed hourly GHA off by " + c.GhaHourErrArcmin.ToString("+0.00;-0.00", Inv) + "'; explained residual " + res.ToString("+0.0;-0.0", Inv) + " s)" : "")
                + " (bound " + c.Tol + " s)");
            Assert.That(Math.Abs(res), Is.LessThanOrEqualTo(c.Tol));
        }

        [Test]
        public void TimeOfLanSummary()
        {
            double worstGha = 0.0, worstEot = 0.0, worstMer = 0.0, worstErr = 0.0, worstLon = 0.0;
            foreach (LanCase c in LanCases())
            {
                double res = Math.Abs(LanResidualSeconds(c, out _));
                if (c.Erratum) worstErr = Math.Max(worstErr, res);
                else if (c.Tol == LanFromMerPassTolSeconds) worstMer = Math.Max(worstMer, res);
                else if (c.Tol == 1.0) worstEot = Math.Max(worstEot, res);
                else worstGha = Math.Max(worstGha, res);
                if (!double.IsNaN(c.PrintedLonEast) && !c.Erratum)
                    worstLon = Math.Max(worstLon, Math.Abs(Angles.Norm180(MeridianPassage.LongitudeFromTransitTime(NavBody.Sun, c.PrintedUt) - c.PrintedLonEast)) * 60.0);
            }
            Console.WriteLine("Time of LAN, |ours - printed|: from the Sun's GHA (2 cases) worst " + worstGha.ToString("F1", Inv) + " s (bound "
                + LanFromGhaTolSeconds + " s); Greenwich from Mer. Pass. + EoT (2 cases) worst " + worstEot.ToString("F1", Inv)
                + " s (bound 1 s); from Mer. Pass. to the minute (2 cases) worst " + worstMer.ToString("F1", Inv) + " s (bound "
                + LanFromMerPassTolSeconds + " s); documented hourly-GHA erratum (4 cases) worst explained residual " + worstErr.ToString("F1", Inv) + " s");
            Console.WriteLine("Longitude from the printed time of LAN with our Sun GHA (2 cases without the erratum): worst " + worstLon.ToString("F3", Inv) + "'");
            Assert.That(LanCases().Count, Is.EqualTo(10));
            Assert.That(worstLon, Is.LessThanOrEqualTo(LongitudeTolArcmin));
        }

        /// <summary>Longitude from the printed UT of LAN with our Sun GHA, against the printed longitude; 1.0′.</summary>
        [TestCaseSource(nameof(AllLanCases))]
        public void LongitudeFromTimeOfLan(object o)
        {
            var c = (LanCase)o;
            if (double.IsNaN(c.PrintedLonEast)) Assert.Pass("no printed longitude-from-time for this case");
            double lon = MeridianPassage.LongitudeFromTransitTime(NavBody.Sun, c.PrintedUt);
            double err = Angles.Norm180(lon - c.PrintedLonEast) * 60.0;
            double res = c.Erratum ? err + c.GhaHourErrArcmin : err; // the printed GHA's error moves the printed time by the same arc
            Console.WriteLine(c.Id + ": longitude error " + err.ToString("+0.00;-0.00", Inv) + "'" + (c.Erratum ? ", explained residual " + res.ToString("+0.00;-0.00", Inv) + "'" : ""));
            Assert.That(Math.Abs(res), Is.LessThanOrEqualTo(LongitudeTolArcmin));
        }

        /// <summary>Evidence for the hourly-GHA erratum (see HourlyGhaErratumIds): our Sun GHA at 04h on the printed
        /// date and the day after, against the printed "4h" value.</summary>
        [TestCase("2024v2_717_ex2_first_estimate", "gha_hour")]
        [TestCase("2024v1_2013_ex2_mer_pass_moving", "gha_hour")]
        [TestCase("2024v1_2013_ex2_mer_pass_moving", "gha_hour_2")]
        public void KnownInconsistent_2024MovingShipHourlyGha(string id, string key)
        {
            Dictionary<string, string> d = FixtureText.SightRows()[id];
            FixtureText.ParseDate(d["date"], out int y, out int m, out int day);
            double printed = FixtureText.SignedDeg(d[key]);
            double same = Almanac.Body(NavBody.Sun, UtTime.FromCalendar(y, m, day, 4, 0, 0)).Gha;
            double next = Almanac.Body(NavBody.Sun, UtTime.FromCalendar(y, m, day, 4, 0, 0) + 1.0).Gha;
            double eSame = Angles.Norm180(same - printed) * 60.0, eNext = Angles.Norm180(next - printed) * 60.0;
            Console.WriteLine(id + " " + key + ": printed " + FixtureText.FormatDm(printed) + ", ours 04h same day " + FixtureText.FormatDm(same)
                + " (" + eSame.ToString("+0.00;-0.00", Inv) + "'), 04h next day " + FixtureText.FormatDm(next) + " (" + eNext.ToString("+0.00;-0.00", Inv) + "')");
            Assert.That(Math.Abs(eSame), Is.GreaterThan(1.0));
            Assert.That(Math.Abs(eNext), Is.LessThanOrEqualTo(0.2));
        }

        /// <summary>
        /// "Time is longitude", 4 s of time per 1′: the 2002 art. 2010 estimates convert the DR longitude's distance
        /// from the 150° W zone meridian to time (7°23′ W → +29m32s, 7°25.2′ → +29m41s, printed to 1 s = 0.25′).
        /// </summary>
        [TestCase("dlon_arc", "dlon_time")]
        [TestCase("dlon_arc_2", "dlon_time_2")]
        public void ArcToTimeFourSecondsPerArcmin(string arcKey, string timeKey)
        {
            Dictionary<string, string> d = FixtureText.SightRows()["2002_2010_lan_sun"];
            double arcWest = FixtureText.SignedDeg(d[arcKey].Replace("W", "")); // printed "7 23 W", "7 25.2"
            string t = d[timeKey]; // "+29 min. 32 sec"
            var n = System.Text.RegularExpressions.Regex.Matches(t, @"\d+");
            double seconds = double.Parse(n[0].Value, Inv) * 60.0 + double.Parse(n[1].Value, Inv);
            // A local transit `seconds` after the zone meridian's transit means `arcWest` west of it.
            double lon = MeridianPassage.LongitudeFromTransitTime(12.0 + seconds / 3600.0, 12.0);
            Console.WriteLine(arcKey + ": " + t + " -> " + (lon * 60.0).ToString("F2", Inv) + "' (printed " + (-arcWest * 60.0).ToString("F1", Inv) + "')");
            Assert.That(Math.Abs(lon * 60.0 + arcWest * 60.0), Is.LessThanOrEqualTo(0.125 + 1e-9)); // half a printed second
            Assert.That(MeridianPassage.SecondsPerArcmin, Is.EqualTo(4.0));
        }

        // ------------------------------------------------------------------ Mer. Pass. and equation of time as printed

        sealed class PageCase
        {
            public string Label, Kind;
            public double Printed, Ours, Exact; // minutes (Mer. Pass.) or seconds (EoT)
            public override string ToString() => Label;
        }

        static List<PageCase> pageCases;

        static List<PageCase> PageCases()
        {
            if (pageCases != null) return pageCases;
            var list = new List<PageCase>();
            foreach (string[] r in Tsv.ReadRows(FixturePath.Of("bowditch_almanac_excerpts.tsv")))
            {
                string q = r[5];
                if (r[0] == "edition" || r[4] == "Aries" || (!q.StartsWith("mer_pass") && !q.StartsWith("eqn_of_time"))) continue;
                string date = r[2];
                int y = int.Parse(date.Substring(0, 4), Inv), mo = int.Parse(date.Substring(5, 2), Inv), dd = int.Parse(date.Substring(8, 2), Inv);
                NavBody body = (NavBody)Enum.Parse(typeof(NavBody), r[4]);
                string v = r[6].Trim();
                var c = new PageCase { Label = r[1] + " " + date + " " + r[4] + " " + q + " [" + v + "]" };
                if (q.StartsWith("eqn_of_time"))
                {
                    // printed "mm ss", unsigned (the sign is shown by shading, not transcribed)
                    bool noon = q.EndsWith("12h");
                    c.Kind = "Sun eqn of time (s)";
                    c.Printed = FixtureText.DegMinToArcmin(v);
                    c.Ours = Math.Abs(MeridianPassage.EquationOfTimePrintedSeconds(y, mo, dd, noon));
                    c.Exact = Math.Abs(MeridianPassage.EquationOfTimeMin(UtTime.FromCalendar(y, mo, dd, noon ? 12 : 0, 0, 0)) * 60.0);
                }
                else
                {
                    bool upper = q != "mer_pass_lower";
                    c.Kind = (body == NavBody.Moon ? "Moon" : body == NavBody.Sun ? "Sun" : "planet") + " mer pass (min)";
                    c.Printed = FixtureText.DegMinToArcmin(v); // "hh mm" → minutes
                    c.Ours = MeridianPassage.GreenwichMerPass(body, y, mo, dd, upper) * 60.0;
                    c.Exact = MeridianPassage.GreenwichMerPassHours(body, y, mo, dd, upper) * 60.0;
                }
                list.Add(c);
            }
            return pageCases = list;
        }

        static IEnumerable<object> AllPageCases()
        {
            foreach (PageCase c in PageCases()) yield return c;
        }

        /// <summary>Printed to 1 min (Mer. Pass.) or 1 s (equation of time): ours within one printed unit.</summary>
        [TestCaseSource(nameof(AllPageCases))]
        public void MerPassAndEquationOfTimeMatchPrinted(object o)
        {
            var c = (PageCase)o;
            Assert.That(Math.Abs(c.Ours - c.Printed), Is.LessThanOrEqualTo(1.0 + 1e-9), c.Label + " ours " + c.Exact.ToString("F2", Inv));
        }

        [Test]
        public void MerPassAndEquationOfTimeSummary()
        {
            Console.WriteLine("Mer. Pass. (1 min) and equation of time (1 s) vs printed daily pages: exact / off one unit / more; worst |exact - printed|");
            var kinds = new List<string>();
            foreach (PageCase c in PageCases()) if (!kinds.Contains(c.Kind)) kinds.Add(c.Kind);
            foreach (string k in kinds)
            {
                int a = 0, b = 0, m = 0;
                double worst = 0.0;
                string at = "";
                foreach (PageCase c in PageCases())
                {
                    if (c.Kind != k) continue;
                    long u = (long)Math.Round(Math.Abs(c.Ours - c.Printed));
                    if (u == 0) a++; else if (u == 1) b++; else m++;
                    double e = Math.Abs(c.Exact - c.Printed);
                    if (e >= worst) { worst = e; at = c.Label; }
                    if (u >= 1) Console.WriteLine("    off " + u + ": " + c.Label + " ours exact " + c.Exact.ToString("F2", Inv));
                }
                Console.WriteLine("  " + k.PadRight(22) + " n=" + (a + b + m).ToString().PadLeft(2) + " exact " + a + " off1 " + b + " more " + m
                    + "  worst exact-printed " + worst.ToString("F2", Inv) + " at " + at);
            }
            Assert.That(PageCases().Count, Is.EqualTo(42)); // 12 planet, 6 Sun, 12 Moon, 12 EoT
            foreach (PageCase c in PageCases()) Assert.That(Math.Abs(c.Ours - c.Printed), Is.LessThanOrEqualTo(1.0 + 1e-9), c.Label);
        }

        // ------------------------------------------------------------------ known source inconsistencies (kept)

        /// <summary>
        /// Bowditch 2002 art. 2010 (LAN example). The statement gives height of eye 45 ft but the form prints
        /// "Dip (48 ft) -6.7'"; the prose says LAN "12-28-30" and Dec N19°19.1′/19.3′ but the statement and form use
        /// 12-23-30 and N19°09.0′/09.2′, and the printed latitude 39°42.2′ follows the form. Evidence: our dip for 48 ft
        /// matches the printed −6.7′ and for 45 ft does not; our Sun Dec at 22-23-30 UT agrees with the form's Dec,
        /// and the prose Dec is about 10′ away at either time.
        /// </summary>
        [Test]
        public void KnownInconsistent_2002LanExample()
        {
            Dictionary<string, string> d = FixtureText.SightRows()["2002_2010_lan_sun"];
            double printedDip = double.Parse(d["dip"], Inv);
            double dip45 = -Corrections.DipArcmin(45.0 * 0.3048), dip48 = -Corrections.DipArcmin(48.0 * 0.3048);
            Console.WriteLine("dip printed " + printedDip + "', ours 45 ft " + dip45.ToString("F2", Inv) + "', 48 ft " + dip48.ToString("F2", Inv) + "'");
            Assert.That(AlmanacRounding.Tenth(dip48), Is.EqualTo(printedDip).Within(1e-9));
            Assert.That(AlmanacRounding.Tenth(dip45), Is.Not.EqualTo(printedDip).Within(1e-9));

            double formUt = ParseUt(d["date"], d["time_ut"]);           // 22-23-30
            double proseUt = ParseUt(d["date"], d["time_lan_prose"]) + 10.0 / 24.0; // 12-28-30 ZT, ZD +10
            double formDec = FixtureText.SignedDeg(d["dec_total"]), proseDec = FixtureText.SignedDeg(d["dec_total_prose"]);
            double decForm = Almanac.Body(NavBody.Sun, formUt).Dec, decProse = Almanac.Body(NavBody.Sun, proseUt).Dec;
            Console.WriteLine("Sun Dec at form UT " + FixtureText.FormatDm(decForm) + " (form " + FixtureText.FormatDm(formDec) + "), at prose UT "
                + FixtureText.FormatDm(decProse) + " (prose " + FixtureText.FormatDm(proseDec) + ")");
            Assert.That(Math.Abs(decForm - formDec) * 60.0, Is.LessThanOrEqualTo(LatitudePipelineTolArcmin));
            Assert.That(Math.Abs(decProse - proseDec) * 60.0, Is.GreaterThan(5.0));
        }

        /// <summary>
        /// Bowditch 2002 art. 1801 example 2 calls the equation of time on 1995 April 16 "(+) 00m05s" with upper
        /// passage at 11h59m55s, while the same page's rule says the sign is negative when passage is earlier than
        /// 1200. The example agrees with the Almanac's convention (2019 Explanation sec. 18: at 12h a positive value
        /// means passage before 12h); the rule is stated backwards. Evidence: our signed value at 12h and our transit.
        /// </summary>
        [Test]
        public void KnownInconsistent_2002EquationOfTimeSignRule()
        {
            int eot = MeridianPassage.EquationOfTimePrintedSeconds(1995, 4, 16, true);
            double transit = MeridianPassage.GreenwichMerPassHours(NavBody.Sun, 1995, 4, 16);
            Console.WriteLine("1995-04-16 EoT at 12h " + eot + " s, transit " + UtTime.ToDateTime(UtTime.FromCalendar(1995, 4, 16, 0, 0, 0) + transit / 24.0).ToString("HH:mm:ss.f", Inv));
            Assert.That(eot, Is.GreaterThan(0));
            Assert.That(transit, Is.LessThan(12.0));
        }

        /// <summary>
        /// Bowditch 2024 Vol. I art. 1712 ex. 1 and Vol. II art. 309 ex. 1 print longitude 127°37.2′ W as
        /// "8h18m29s", which is 124°37.25′; the printed GMT (LMT 17h24m18s → 1h42m47s next day) follows the printed
        /// time, not the arc (127°37.2′ is 8h30m29s). Longitude from the printed LMT and GMT is 124°37.25′ W, exactly
        /// 3° from the printed arc. Kept as an erratum (wrong digit in the hours/minutes of the conversion).
        /// </summary>
        [TestCase("2024v1_1712_ex1_lmt_to_gmt", "dr_lon", "lmt", "time_ut")]
        [TestCase("2024v2_309_ex1", "longitude", "lmt", "time_ut")]
        public void KnownInconsistent_2024LmtToGmtArcToTime(string id, string lonKey, string lmtKey, string gmtKey)
        {
            Dictionary<string, string> d = FixtureText.SightRows()[id];
            double lmt = FixtureText.Hours(d[lmtKey]), gmt = FixtureText.Hours(d[gmtKey]) + 24.0; // GMT is on the next day
            // The event at LMT `lmt` happens at Greenwich at UT `lmt` and here at UT `gmt`: later here means west.
            double lon = MeridianPassage.LongitudeFromTransitTime(gmt, lmt);
            double printedArc = FixtureText.SignedDeg(d[lonKey]);
            double gapArcmin = (lon - printedArc) * 60.0;
            Console.WriteLine(id + ": longitude from printed LMT/GMT " + (lon * 60.0).ToString("F2", Inv) + "', printed arc "
                + (printedArc * 60.0).ToString("F1", Inv) + "', gap " + gapArcmin.ToString("F2", Inv) + "'");
            Assert.That(Math.Abs(gapArcmin - 180.0), Is.LessThanOrEqualTo(0.1));
        }

        /// <summary>
        /// Bowditch 2024 Vol. I art. 1712 ex. 2 prints dλ "− 15" (minutes) for 63°24.4′ E against the 60° E zone
        /// meridian (LMT 0525 → ZT 0510); 3°24.4′ is 13.6 min. Kept: our longitude from the printed LMT and ZT is
        /// 63°45′ E, 20.6′ east of the printed position.
        /// </summary>
        [Test]
        public void KnownInconsistent_2024LmtToZtDifference()
        {
            Dictionary<string, string> d = FixtureText.SightRows()["2024v1_1712_ex2_lmt_to_zt"];
            double lmt = HhmmHours(d["lmt"]), zt = HhmmHours(d["zone_time"]);
            // At the zone meridian (60° E) the same LMT reading occurs at ZT = LMT; here it occurs at ZT `zt`.
            double lon = 60.0 + MeridianPassage.LongitudeFromTransitTime(zt, lmt);
            double printed = FixtureText.SignedDeg(d["dr_lon"]);
            double gap = (lon - printed) * 60.0;
            Console.WriteLine("2024v1_1712_ex2: longitude from printed LMT/ZT " + FixtureText.FormatDm(lon) + " E, printed " + FixtureText.FormatDm(printed) + " E, gap " + gap.ToString("F1", Inv) + "'");
            Assert.That(gap, Is.EqualTo(20.6).Within(0.05));
        }

        // ------------------------------------------------------------------ properties

        static readonly double[] PropertyUts =
        {
            UtTime.FromCalendar(1995, 5, 16, 6, 0, 0), UtTime.FromCalendar(2019, 4, 21, 18, 0, 0),
            UtTime.FromCalendar(2024, 6, 2, 0, 0, 0), UtTime.FromCalendar(2030, 12, 31, 12, 0, 0),
        };

        static readonly double[] PropertyLons = { -157.4, -45.0, 0.0, 33.3, 112.9, 179.5 };

        /// <summary>SELF-CONSISTENCY: at the returned transit the body's LHA is 0° (or 180°) to &lt; 0.01′.</summary>
        [Test]
        public void TransitSatisfiesLhaZero()
        {
            double worst = 0.0;
            string at = "";
            foreach (double ut in PropertyUts)
                foreach (double lon in PropertyLons)
                    foreach (bool upper in new[] { true, false })
                    {
                        for (int b = 0; b < 6; b++)
                        {
                            var body = (NavBody)b;
                            double t = MeridianPassage.TransitUt(body, ut, lon, upper);
                            double lha = SightReduction.Lha(Almanac.Body(body, t).Gha, lon);
                            double err = Math.Abs(Angles.Norm180(lha - (upper ? 0.0 : 180.0))) * 60.0;
                            if (err > worst) { worst = err; at = body + " lon " + lon + (upper ? " upper" : " lower"); }
                            Assert.That(Math.Abs(t - ut), Is.LessThanOrEqualTo(0.53), "nearest transit");
                        }
                        foreach (int star in new[] { 0, 18, 49, 57 })
                        {
                            double t = MeridianPassage.StarTransitUt(star, ut, lon, upper);
                            Almanac.Star(star, t, out double sha, out _);
                            double lha = SightReduction.Lha(Almanac.GhaAries(t) + sha, lon);
                            double err = Math.Abs(Angles.Norm180(lha - (upper ? 0.0 : 180.0))) * 60.0;
                            if (err > worst) { worst = err; at = "star " + star + " lon " + lon + (upper ? " upper" : " lower"); }
                            Assert.That(Math.Abs(t - ut), Is.LessThanOrEqualTo(0.5), "nearest transit");
                        }
                    }
            Console.WriteLine("Self-consistency: |LHA - 0/180| at transit, worst " + worst.ToString("E2", Inv) + "' at " + at);
            Assert.That(worst, Is.LessThan(0.01));
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>UT from a printed date and a printed time ("22h24m47s", "4h26m12s May 31", "12-25-32", "1424", "12h00m37s").</summary>
        static double ParseUt(string date, string time)
        {
            FixtureText.ParseDate(date, out int y, out int m, out int d);
            double h = System.Text.RegularExpressions.Regex.IsMatch(time.Trim(), @"^\d{4}$") ? HhmmHours(time) : FixtureText.Hours(time);
            return UtTime.FromCalendar(y, m, d, 0, 0, 0) + h / 24.0;
        }

        static double HhmmHours(string s)
        {
            string t = s.Trim().Substring(0, 4);
            return int.Parse(t.Substring(0, 2), Inv) + int.Parse(t.Substring(2, 2), Inv) / 60.0;
        }
    }
}
