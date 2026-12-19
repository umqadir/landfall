using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Landfall.Core.Tests
{
    /// <summary>
    /// Latitude by Polaris against the printed Polaris tables (Nautical Almanac 1994 column reproduced in Bowditch 2002,
    /// and the complete 2019 tables), the worked examples (Bowditch 2002 art. 2012, 2024 Vol. I art. 2015 and Vol. II
    /// art. 718, Almanac 2019 p. 275 illustration), and self-consistency over a grid.
    /// </summary>
    public class PolarisTests
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>
        /// a0, a1, a2 against a printed table entry: the contract's 0.1′ plus half a unit (0.05′) for the printed
        /// rounding. Worked examples interpolate a0 between rounded entries and round again: one more 0.05′.
        /// </summary>
        const double TableTolArcmin = 0.15, ExampleA0TolArcmin = 0.2;

        /// <summary>Azimuth table entries (printed to 0.1°): one printed unit.</summary>
        const double AzimuthTolDeg = 0.1;

        /// <summary>Latitude from a Polaris sight: the contract's 1.0′ for full sight pipelines.</summary>
        const double LatitudeTolArcmin = 1.0;

        static readonly string[] MonthKeys = { "jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec" };

        // ------------------------------------------------------------------ printed tables

        sealed class TableCase
        {
            public string Source, Table, Label;
            public int Year;
            public double Printed, Ours, Unit; // arcmin (a0..a2) or degrees (azimuth)
            public override string ToString() => Label;
        }

        static List<TableCase> tableCases;

        static List<TableCase> TableCases()
        {
            if (tableCases != null) return tableCases;
            var list = new List<TableCase>();

            // 1994, LHA Aries 160°-169° column (Bowditch 2002 Figure 2012).
            foreach (string[] r in Tsv.ReadRows(FixturePath.Of("bowditch_almanac_excerpts.tsv")))
            {
                if (r[4] != "Polaris") continue;
                string q = r[5], v = r[6].Trim();
                var c = new TableCase { Source = "1994", Year = 1994, Unit = 0.1, Label = "1994 " + q + " [" + v + "]" };
                if (q.StartsWith("a0_lha_"))
                {
                    int lha = int.Parse(q.Substring(7), Inv);
                    c.Table = "a0";
                    // Printed "1 24.1" on rows 0, 5, 10, minutes only between; the column is all 1°.
                    c.Printed = v.Contains(" ") ? FixtureText.DegMinToArcmin(v) : 60.0 + Num(v);
                    c.Ours = Polaris.A0(lha, 1994);
                }
                else if (q.StartsWith("a1_"))
                {
                    c.Table = "a1";
                    c.Printed = Num(v);
                    c.Ours = Polaris.A1(165.0, Num(q.Substring(q.LastIndexOf('_') + 1)), 1994);
                }
                else if (q.StartsWith("a2_"))
                {
                    c.Table = "a2";
                    c.Printed = Num(v);
                    c.Ours = Polaris.A2(165.0, 1994, Array.IndexOf(MonthKeys, q.Substring(q.LastIndexOf('_') + 1)) + 1);
                }
                else if (q.StartsWith("azimuth_"))
                {
                    c.Table = "azimuth";
                    c.Printed = Num(v);
                    c.Ours = Polaris.Azimuth(165.0, Num(q.Substring(q.LastIndexOf('_') + 1)), 1994);
                }
                else throw new FormatException(q);
                list.Add(c);
            }

            // 2019, complete tables pp. 274-276.
            foreach (string[] r in Tsv.ReadRows(FixturePath.Of("almanac_polaris_tables.tsv")))
            {
                if (r[0] == "illustration") continue;
                var c = new TableCase { Source = "2019", Year = 2019, Unit = 0.1, Table = r[0], Label = "2019 " + r[0] + " " + r[1] + " " + r[2] + " [" + r[3] + "]" };
                int lha = int.Parse(r[1], Inv);
                double mid = lha + 5.0;
                switch (r[0])
                {
                    case "a0": c.Printed = FixtureText.DegMinToArcmin(r[3]); c.Ours = Polaris.A0(lha, 2019); break;
                    case "a1": c.Printed = Num(r[3]); c.Ours = Polaris.A1(mid, Num(r[2]), 2019); break;
                    case "a2": c.Printed = Num(r[3]); c.Ours = Polaris.A2(mid, 2019, MonthOf(r[2])); break;
                    case "azimuth": c.Printed = Num(r[3]); c.Ours = Polaris.Azimuth(mid, Num(r[2]), 2019); break;
                    default: throw new FormatException(r[0]);
                }
                list.Add(c);
            }
            return tableCases = list;
        }

        static double Residual(TableCase c) =>
            c.Table == "azimuth" ? Angles.Norm180(c.Ours - c.Printed) : c.Ours - c.Printed;

        static IEnumerable<object> AllTableCases()
        {
            foreach (TableCase c in TableCases()) yield return c;
        }

        [TestCaseSource(nameof(AllTableCases))]
        public void TableEntryMatchesPrinted(object o)
        {
            var c = (TableCase)o;
            double tol = c.Table == "azimuth" ? AzimuthTolDeg : TableTolArcmin;
            Assert.That(Math.Abs(Residual(c)), Is.LessThanOrEqualTo(tol + 1e-9),
                c.Label + ": ours " + c.Ours.ToString("F3", Inv));
        }

        [Test]
        public void TableSummary()
        {
            Console.WriteLine("Polaris tables: ours (unrounded) vs printed. a0/a1/a2 bound " + TableTolArcmin + "' (0.1' + half a printed unit); azimuth bound " + AzimuthTolDeg + " deg.");
            Console.WriteLine("Rounded to the printed unit: exact / off one unit / more; unrounded residual ours - printed: mean, RMS, worst.");
            int total = 0;
            foreach (string src in new[] { "1994", "2019" })
                foreach (string t in new[] { "a0", "a1", "a2", "azimuth" })
                {
                    int n = 0, exact = 0, one = 0, more = 0;
                    double sum = 0.0, sum2 = 0.0, worst = 0.0;
                    string at = "";
                    var hist = new int[7]; // |residual| in bins of 0.025 (unit of the table)
                    foreach (TableCase c in TableCases())
                    {
                        if (c.Source != src || c.Table != t) continue;
                        double res = Residual(c);
                        long units = (long)Math.Round(Math.Abs(AlmanacRounding.Round(c.Printed + res, c.Unit) - c.Printed) / c.Unit);
                        if (units == 0) exact++; else if (units == 1) one++; else more++;
                        n++; sum += res; sum2 += res * res;
                        if (Math.Abs(res) >= worst) { worst = Math.Abs(res); at = c.Label; }
                        hist[Math.Min(6, (int)(Math.Abs(res) / 0.025))]++;
                    }
                    if (n == 0) continue;
                    total += n;
                    Console.WriteLine("  " + src + " " + t.PadRight(7) + " n=" + n.ToString().PadLeft(3) + "  exact " + exact.ToString().PadLeft(3)
                        + "  off1 " + one.ToString().PadLeft(3) + "  more " + more + "  mean " + (sum / n).ToString("+0.000;-0.000", Inv)
                        + "  rms " + Math.Sqrt(sum2 / n).ToString("F3", Inv) + "  worst " + worst.ToString("F3", Inv) + " at " + at);
                    Console.WriteLine("        |residual| histogram (0-0.025-0.05-0.075-0.1-0.125-0.15-): " + string.Join(" ", hist));
                }
            Polaris.MeanPlace(1994, out double sha94, out double dec94);
            Polaris.MeanPlace(2019, out double sha19, out double dec19);
            Console.WriteLine("  our mean place 1994: SHA " + FixtureText.FormatDm(sha94) + " Dec N" + FixtureText.FormatDm(dec94)
                + "; 2019: SHA " + FixtureText.FormatDm(sha19) + " Dec N" + FixtureText.FormatDm(dec19));
            Assert.That(total, Is.EqualTo(43 + 1512));
            foreach (TableCase c in TableCases())
                Assert.That(Math.Abs(Residual(c)), Is.LessThanOrEqualTo((c.Table == "azimuth" ? AzimuthTolDeg : TableTolArcmin) + 1e-9), c.Label);
        }

        // ------------------------------------------------------------------ worked examples

        sealed class Example
        {
            public string Id;
            public int Year, Month;
            public double Ut;              // UT of the sight
            public double LonEast;         // printed longitude
            public double Ho;              // printed Ho, degrees
            public double LhaPrinted;      // printed LHA Aries, degrees
            public double GhaPrinted;      // printed GHA Aries at the sight, degrees
            public double ApproxLat;       // DR / approximate latitude used for a1
            public double A0, A1, A2;      // printed, arcmin
            public double Latitude;        // printed, degrees
            public override string ToString() => Id;
        }

        static List<Example> examples;

        static List<Example> Examples()
        {
            if (examples != null) return examples;
            var list = new List<Example>();
            var sights = FixtureText.SightRows();
            foreach (string id in new[] { "2002_2012_polaris", "2024v1_2015_ex_polaris", "2024v2_718_ex_polaris" })
            {
                Dictionary<string, string> s = sights[id];
                FixtureText.ParseDate(s["date"], out int y, out int m, out int d);
                FixtureText.ParseHms(s["time_ut"], out int hh, out int mm, out int ss);
                list.Add(new Example
                {
                    Id = "Bowditch " + id,
                    Year = y, Month = m,
                    Ut = UtTime.FromCalendar(y, m, d, hh, mm, ss),
                    LonEast = FixtureText.SignedDeg(s["dr_lon"]),
                    Ho = FixtureText.SignedDeg(s.ContainsKey("ho_form") ? s["ho_form"] : s["ho"]),
                    LhaPrinted = FixtureText.SignedDeg(s["lha_aries"]),
                    GhaPrinted = FixtureText.SignedDeg(s["gha_aries"]),
                    ApproxLat = FixtureText.SignedDeg(s["dr_lat"]),
                    A0 = FixtureText.DegMinToArcmin(s["a0"]),
                    A1 = Num(s["a1"]),
                    A2 = Num(s["a2"]),
                    Latitude = FixtureText.SignedDeg(s["latitude"]),
                });
            }
            // Almanac 2019, p. 275 illustration.
            var ill = new Dictionary<string, string>();
            foreach (string[] r in Tsv.ReadRows(FixturePath.Of("almanac_polaris_tables.tsv")))
                if (r[0] == "illustration") ill[r[1]] = r[3];
            FixtureText.ParseHms(ill["time_ut"], out int ih, out int im, out int isec);
            FixtureText.ParseDate(ill["date"], out int iy, out int imo, out int iday);
            list.Add(new Example
            {
                Id = "Almanac 2019 p275 illustration",
                Year = iy, Month = MonthOf(ill["a2_month"]),
                Ut = UtTime.FromCalendar(iy, imo, iday, ih, im, isec),
                LonEast = FixtureText.SignedDeg(ill["longitude"]),
                Ho = FixtureText.SignedDeg(ill["ho"]),
                LhaPrinted = FixtureText.SignedDeg(ill["lha_aries"]),
                GhaPrinted = FixtureText.SignedDeg(ill["gha_aries_23h"]) + FixtureText.SignedDeg(ill["increment_18m56s"]),
                ApproxLat = Num(ill["a1_lat"]),
                A0 = FixtureText.DegMinToArcmin(ill["a0"]),
                A1 = Num(ill["a1"]),
                A2 = Num(ill["a2"]),
                Latitude = FixtureText.SignedDeg(ill["latitude"]),
            });
            return examples = list;
        }

        static IEnumerable<object> AllExamples()
        {
            foreach (Example e in Examples()) yield return e;
        }

        /// <summary>Our a0, a1, a2 at the printed LHA Aries, latitude and month vs the printed ones.</summary>
        [TestCaseSource(nameof(AllExamples))]
        public void ExampleCorrectionsMatchPrinted(object o)
        {
            var e = (Example)o;
            double lha = e.LhaPrinted, mid = Polaris.ColumnMiddle(lha);
            double a0 = Polaris.A0(lha, e.Year);
            double a1 = Polaris.A1(mid, Polaris.NearestLatitudeRow(e.ApproxLat), e.Year);
            double a2 = Polaris.A2(mid, e.Year, e.Month);
            PolarisLatitude t = Polaris.LatitudeAlmanac(e.Ho, lha, e.ApproxLat, e.Year, e.Month);
            Console.WriteLine(e.Id + ": a0 " + a0.ToString("F3", Inv) + " (printed " + e.A0.ToString("F1", Inv) + ", table method " + t.A0.ToString("F1", Inv)
                + ")  a1 " + a1.ToString("F3", Inv) + " (" + e.A1.ToString("F1", Inv) + ")  a2 " + a2.ToString("F3", Inv) + " (" + e.A2.ToString("F1", Inv) + ")");
            Assert.That(Math.Abs(a0 - e.A0), Is.LessThanOrEqualTo(ExampleA0TolArcmin), "a0");
            Assert.That(Math.Abs(a1 - e.A1), Is.LessThanOrEqualTo(TableTolArcmin), "a1");
            Assert.That(Math.Abs(a2 - e.A2), Is.LessThanOrEqualTo(TableTolArcmin), "a2");
        }

        /// <summary>
        /// Latitude from the printed Ho and printed LHA Aries (rigorous with Polaris' place at the sight's UT, and the
        /// table method), and the full pipeline from the printed UT and longitude with our GHA Aries; 1.0′.
        /// Known inconsistency, kept: Bowditch 2002 art. 2012 dates its example 1994 April 21 but prints GHA Aries
        /// 194°32.7′ at 23h, 14.3′ less than ours for that date (our GHA Aries is checked against USNO in
        /// AlmanacAriesTests); the example's a0/a1/a2 and latitude follow its printed LHA. The pipeline with our GHA
        /// moves the latitude by 0.2′ only, because Polaris latitude is insensitive to LHA.
        /// </summary>
        [TestCaseSource(nameof(AllExamples))]
        public void ExampleLatitudeMatchesPrinted(object o)
        {
            var e = (Example)o;
            double[] errs = ExampleErrors(e);
            Console.WriteLine(e.Id + ": latitude error (arcmin) rigorous/printed LHA " + errs[0].ToString("+0.00;-0.00", Inv)
                + ", table/printed LHA " + errs[1].ToString("+0.00;-0.00", Inv) + ", rigorous/our GHA " + errs[2].ToString("+0.00;-0.00", Inv)
                + ", table/our GHA " + errs[3].ToString("+0.00;-0.00", Inv) + "; our GHA Aries - printed "
                + (Angles.Norm180(Almanac.GhaAries(e.Ut) - e.GhaPrinted) * 60.0).ToString("+0.0;-0.0", Inv) + "'");
            foreach (double err in errs) Assert.That(Math.Abs(err), Is.LessThanOrEqualTo(LatitudeTolArcmin));
        }

        static double[] ExampleErrors(Example e)
        {
            Almanac.Star(Polaris.StarIndex, e.Ut, out double sha, out double dec);
            double rigPrinted = Polaris.LatitudeRigorous(e.Ho, e.LhaPrinted, sha, dec);
            double tabPrinted = Polaris.LatitudeAlmanac(e.Ho, e.LhaPrinted, e.ApproxLat, e.Year, e.Month).Latitude;
            double rigOurs = Polaris.LatitudeRigorous(e.Ho, e.Ut, e.LonEast);
            double tabOurs = Polaris.LatitudeAlmanac(e.Ho, e.Ut, e.LonEast, e.ApproxLat).Latitude;
            return new[]
            {
                (rigPrinted - e.Latitude) * 60.0, (tabPrinted - e.Latitude) * 60.0,
                (rigOurs - e.Latitude) * 60.0, (tabOurs - e.Latitude) * 60.0,
            };
        }

        /// <summary>
        /// Bowditch 2024 prints LHA Aries 327°38.8′ although its own GHA Aries 77°45.9′ and longitude 110°07.3′ W give
        /// 327°38.6′ (fixture note on lha_aries). Kept: the table entries are checked at the printed LHA; the 0.2′
        /// changes a0 by under 0.01′ there.
        /// </summary>
        [Test]
        public void KnownInconsistent_2024LhaAriesArithmetic()
        {
            Dictionary<string, string> s = FixtureText.SightRows()["2024v2_718_ex_polaris"];
            double fromParts = Angles.Norm360(FixtureText.SignedDeg(s["gha_aries"]) + FixtureText.SignedDeg(s["longitude"]));
            double printed = FixtureText.SignedDeg(s["lha_aries"]);
            double diffArcmin = (printed - fromParts) * 60.0;
            double da0 = Polaris.A0(printed, 2024) - Polaris.A0(fromParts, 2024);
            Console.WriteLine("2024 Polaris example: printed LHA - (GHA + lon) = " + diffArcmin.ToString("F2", Inv) + "'; a0 changes by " + da0.ToString("F4", Inv) + "'");
            Assert.That(diffArcmin, Is.EqualTo(0.2).Within(1e-6));
            Assert.That(Math.Abs(da0), Is.LessThan(0.01));
        }

        // ------------------------------------------------------------------ properties

        static readonly double[] GridUts =
        {
            UtTime.FromCalendar(2024, 1, 15, 3, 0, 0), UtTime.FromCalendar(2024, 4, 15, 9, 0, 0),
            UtTime.FromCalendar(2024, 7, 15, 15, 0, 0), UtTime.FromCalendar(2024, 10, 15, 21, 0, 0),
        };

        /// <summary>
        /// SELF-CONSISTENCY (not a reference comparison): Hc from SightReduction.HcZn for Polaris' own GHA/Dec, fed back
        /// to LatitudeRigorous, returns the latitude to &lt; 0.001′ for latitudes 5°-85° and every 1° of LHA Aries.
        /// </summary>
        [Test]
        public void RigorousInvertsHcZn()
        {
            double worst = 0.0;
            string at = "";
            foreach (double ut in GridUts)
            {
                Almanac.Star(Polaris.StarIndex, ut, out double sha, out double dec);
                for (int lat = 5; lat <= 85; lat += 5)
                    for (int lha = 0; lha < 360; lha++)
                    {
                        SightReduction.HcZn(lat, dec, Angles.Norm360(lha + sha), out double hc, out _);
                        double err = Math.Abs(Polaris.LatitudeRigorous(hc, lha, sha, dec) - lat) * 60.0;
                        if (err > worst) { worst = err; at = "lat " + lat + " LHA Aries " + lha; }
                    }
            }
            Console.WriteLine("Self-consistency: LatitudeRigorous(HcZn) worst " + worst.ToString("E2", Inv) + "' at " + at);
            Assert.That(worst, Is.LessThan(0.001));
        }

        /// <summary>
        /// MEASUREMENT: the Almanac's method against the rigorous latitude, Polaris at its true place, over latitudes
        /// 5°-85°, every 1° of LHA Aries, four dates in 2024. Two forms: the formula itself (unrounded a0, a1, a2 at the
        /// exact LHA, latitude and instant) and the table method as a navigator works it (LatitudeAlmanac: 0.1′
        /// entries, column and nearest-row lookup, month row). Asserted against the 1.0′ contract inside the table's
        /// latitude range (to 68°; above that a1 is taken from the 68° row); the worst cases are reported.
        /// </summary>
        [Test]
        public void AlmanacMethodVersusRigorous()
        {
            double worstFormula = 0.0, worstTable = 0.0, worstTableHigh = 0.0, worstFormulaHigh = 0.0;
            string atFormula = "", atTable = "", atTableHigh = "", atFormulaHigh = "";
            var byLat = new SortedDictionary<int, double>();
            foreach (double ut in GridUts)
            {
                DateTime dt = UtTime.ToDateTime(ut);
                Almanac.Star(Polaris.StarIndex, ut, out double sha, out double dec);
                for (int lat = 5; lat <= 85; lat += 5)
                    for (int lha = 0; lha < 360; lha++)
                    {
                        SightReduction.HcZn(lat, dec, Angles.Norm360(lha + sha), out double ho, out _);
                        double formula = ho + (Polaris.A0(lha, dt.Year) + Polaris.A1(lha, lat, dt.Year) + Polaris.A2AtTime(lha, ut) - 60.0) / 60.0;
                        double table = Polaris.LatitudeAlmanac(ho, lha, lat, dt.Year, dt.Month).Latitude;
                        double ef = Math.Abs(formula - lat) * 60.0, et = Math.Abs(table - lat) * 60.0;
                        string where = dt.ToString("yyyy-MM-dd HH", Inv) + "h lat " + lat + " LHA Aries " + lha;
                        if (lat <= 68)
                        {
                            if (ef > worstFormula) { worstFormula = ef; atFormula = where; }
                            if (et > worstTable) { worstTable = et; atTable = where; }
                        }
                        else
                        {
                            if (ef > worstFormulaHigh) { worstFormulaHigh = ef; atFormulaHigh = where; }
                            if (et > worstTableHigh) { worstTableHigh = et; atTableHigh = where; }
                        }
                        byLat[lat] = Math.Max(byLat.TryGetValue(lat, out double w) ? w : 0.0, et);
                    }
            }
            Console.WriteLine("Almanac method vs rigorous latitude (arcmin), latitudes 5-85, all LHA Aries, 4 dates of 2024:");
            Console.WriteLine("  formula (unrounded a0+a1+a2), lat <= 68: worst " + worstFormula.ToString("F3", Inv) + " at " + atFormula);
            Console.WriteLine("  formula, lat 70-85: worst " + worstFormulaHigh.ToString("F3", Inv) + " at " + atFormulaHigh);
            Console.WriteLine("  table method (LatitudeAlmanac), lat <= 68: worst " + worstTable.ToString("F3", Inv) + " at " + atTable);
            Console.WriteLine("  table method, lat 70-85: worst " + worstTableHigh.ToString("F3", Inv) + " at " + atTableHigh);
            var sb = new System.Text.StringBuilder("  table method worst by latitude:");
            foreach (var kv in byLat) sb.Append(" " + kv.Key + ":" + kv.Value.ToString("F2", Inv));
            Console.WriteLine(sb.ToString());
            Assert.That(worstTable, Is.LessThanOrEqualTo(LatitudeTolArcmin));
            Assert.That(worstFormula, Is.LessThanOrEqualTo(LatitudeTolArcmin));
        }

        // ------------------------------------------------------------------ helpers

        static double Num(string s)
        {
            s = s.Trim().Replace(" ", "");
            if (s.StartsWith("+")) s = s.Substring(1);
            if (s.StartsWith(".")) s = "0" + s;
            return double.Parse(s, Inv);
        }

        static int MonthOf(string s)
        {
            string k = s.Trim().ToLowerInvariant();
            for (int i = 0; i < 12; i++) if (k.StartsWith(MonthKeys[i])) return i + 1;
            throw new FormatException(s);
        }
    }

    /// <summary>Parsing of Bowditch/Almanac printed values shared by the Polaris and meridian-passage tests.</summary>
    static class FixtureText
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly string[] Months = { "jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec" };
        static Dictionary<string, Dictionary<string, string>> sights;

        /// <summary>bowditch_sights.tsv as sight_id → key → value (first occurrence of a key) .</summary>
        public static Dictionary<string, Dictionary<string, string>> SightRows()
        {
            if (sights != null) return sights;
            var all = new Dictionary<string, Dictionary<string, string>>();
            foreach (string[] r in Tsv.ReadRows(FixturePath.Of("bowditch_sights.tsv")))
            {
                if (r[0] == "sight_id") continue;
                if (!all.TryGetValue(r[0], out Dictionary<string, string> d)) all[r[0]] = d = new Dictionary<string, string>();
                if (!d.ContainsKey(r[3])) d[r[3]] = r[4];
            }
            return sights = all;
        }

        /// <summary>All values of `key` for `id`, in file order (keys repeat across pages of a worked example).</summary>
        public static List<string> Values(string id, string key)
        {
            var list = new List<string>();
            foreach (string[] r in Tsv.ReadRows(FixturePath.Of("bowditch_sights.tsv")))
                if (r[0] == id && r[3] == key) list.Add(r[4]);
            return list;
        }

        /// <summary>The note column of the first row of `id` with `key`.</summary>
        public static string Note(string id, string key)
        {
            foreach (string[] r in Tsv.ReadRows(FixturePath.Of("bowditch_sights.tsv")))
                if (r[0] == id && r[3] == key) return r.Length > 5 ? r[5] : "";
            return "";
        }

        /// <summary>
        /// Degrees from a printed angle: "16 11.3", "15 43.6N", "N 49 58.5", "L 40 04.3 N", "110 07.3 W", "+1 25.4",
        /// "W 37 14", "-37 14", "161 14.0N", "N 25"; S and W negative.
        /// </summary>
        public static double SignedDeg(string s)
        {
            s = s.Trim();
            double sign = 1.0;
            if (s.IndexOf('S') >= 0 || s.IndexOf('W') >= 0 || s.StartsWith("-")) sign = -1.0;
            MatchCollection m = Regex.Matches(s, @"\d+(\.\d+)?");
            double deg = double.Parse(m[0].Value, Inv);
            double min = m.Count > 1 ? double.Parse(m[1].Value, Inv) : 0.0;
            return sign * (deg + min / 60.0);
        }

        /// <summary>Arcminutes from a printed "d mm.m" (or "+1 25.4", or minutes only "51.2").</summary>
        public static double DegMinToArcmin(string s)
        {
            MatchCollection m = Regex.Matches(s, @"\d+(\.\d+)?");
            if (m.Count == 1) return double.Parse(m[0].Value, Inv);
            return double.Parse(m[0].Value, Inv) * 60.0 + double.Parse(m[1].Value, Inv);
        }

        /// <summary>Hours, minutes, seconds from "12h25m12s June 2", "23-18-56", "22-23-30", "23 18 56", "11h59m55s".</summary>
        public static void ParseHms(string s, out int h, out int m, out int sec)
        {
            Match x = Regex.Match(s, @"(\d+)\s*h\s*(\d+)\s*m\s*(\d+)\s*s");
            if (!x.Success) x = Regex.Match(s, @"(\d+)[- ](\d+)[- ](\d+)");
            if (!x.Success) throw new FormatException(s);
            h = int.Parse(x.Groups[1].Value, Inv);
            m = int.Parse(x.Groups[2].Value, Inv);
            sec = int.Parse(x.Groups[3].Value, Inv);
        }

        /// <summary>Hours from a printed time ("12h00m37s", "12-23-30", "22h24m47s").</summary>
        public static double Hours(string s)
        {
            ParseHms(s, out int h, out int m, out int sec);
            return h + m / 60.0 + sec / 3600.0;
        }

        /// <summary>Date from "June 2, 2024", "April 21, 1994", "16 May 1995", "May 31, 2024".</summary>
        public static void ParseDate(string s, out int y, out int mo, out int d)
        {
            string low = s.ToLowerInvariant();
            mo = 0;
            for (int i = 0; i < 12; i++) if (Regex.IsMatch(low, @"\b" + Months[i])) { mo = i + 1; break; }
            MatchCollection n = Regex.Matches(s, @"\d+");
            if (mo == 0 || n.Count < 2) throw new FormatException(s);
            int a = int.Parse(n[0].Value, Inv), b = int.Parse(n[1].Value, Inv);
            if (a > 31) { y = a; d = b; } else if (b > 31) { y = b; d = a; } else throw new FormatException(s);
        }

        /// <summary>"d mm.mm" of a positive angle in degrees.</summary>
        public static string FormatDm(double deg)
        {
            int d = (int)Math.Floor(deg);
            return d + " " + ((deg - d) * 60.0).ToString("00.00", Inv);
        }
    }
}
