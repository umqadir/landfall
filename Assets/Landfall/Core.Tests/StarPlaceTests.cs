using System;
using System.Collections.Generic;
using System.Globalization;
using NUnit.Framework;

namespace Landfall.Core.Tests
{
    /// <summary>Navigational-star SHA and Dec against USNO and the printed Nautical Almanac.</summary>
    public class StarPlaceTests
    {
        const double ToleranceArcmin = 1.0;

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // ---- USNO Celestial Navigation Data ----

        struct UsnoCase
        {
            public string Utc;
            public int Index;
            public double Sha, Dec;
        }

        static List<UsnoCase> _usno;

        static List<UsnoCase> UsnoCases()
        {
            if (_usno != null) return _usno;
            var numberOf = new Dictionary<string, int>();
            foreach (string[] r in Tsv.ReadRows(FixturePath.Of("usno_star_names.tsv")))
                if (r[0] != "service_name") numberOf[r[0]] = int.Parse(r[1], Inv);
            var list = new List<UsnoCase>();
            foreach (string[] r in Tsv.ReadRows(FixturePath.Of("usno_celnav.tsv")))
            {
                if (r[0] == "utc_iso" || !numberOf.TryGetValue(r[3], out int idx)) continue;
                double gha = double.Parse(r[5], Inv), aries = double.Parse(r[14], Inv);
                list.Add(new UsnoCase
                {
                    Utc = r[0], Index = idx,
                    Sha = Angles.Norm360(gha - aries),
                    Dec = double.Parse(r[6], Inv),
                });
            }
            _usno = list;
            return list;
        }

        static double ParseUt(string iso) => UtTime.FromCalendar(
            int.Parse(iso.Substring(0, 4), Inv), int.Parse(iso.Substring(5, 2), Inv),
            int.Parse(iso.Substring(8, 2), Inv), int.Parse(iso.Substring(11, 2), Inv),
            int.Parse(iso.Substring(14, 2), Inv), double.Parse(iso.Substring(17, 2), Inv));

        /// <summary>Great-circle separation in arcseconds between two (SHA, Dec) places.</summary>
        static double SeparationArcsec(double sha1, double dec1, double sha2, double dec2)
        {
            Vec3d a = Vec3d.FromSpherical(-sha1, dec1), b = Vec3d.FromSpherical(-sha2, dec2);
            double s = Vec3d.Cross(a, b).Length, c = Vec3d.Dot(a, b);
            return Math.Atan2(s, c) * Angles.RadToDeg * 3600.0;
        }

        static double UsnoError(in UsnoCase c, out double dShaArcsec, out double dDecArcsec)
        {
            Almanac.Star(c.Index, ParseUt(c.Utc), out double sha, out double dec);
            dShaArcsec = Angles.Norm180(sha - c.Sha) * 3600.0;
            dDecArcsec = (dec - c.Dec) * 3600.0;
            return SeparationArcsec(sha, dec, c.Sha, c.Dec);
        }

        static IEnumerable<int> StarIndices()
        {
            for (int i = 0; i < NavStars.Count; i++) yield return i;
        }

        [TestCaseSource(nameof(StarIndices))]
        public void MatchesUsno(int index)
        {
            double worst = 0.0;
            string at = "";
            int n = 0;
            foreach (UsnoCase c in UsnoCases())
            {
                if (c.Index != index) continue;
                double err = UsnoError(c, out double dSha, out double dDec);
                if (err >= worst) { worst = err; at = c.Utc + " dSHA " + dSha.ToString("F3", Inv) + "\" dDec " + dDec.ToString("F3", Inv) + "\""; }
                n++;
            }
            Console.WriteLine(index + " " + NavStars.Names[index] + ": worst " + worst.ToString("F3", Inv) + "\" over " + n + " USNO rows, at " + at);
            Assert.That(n, Is.GreaterThan(0));
            Assert.That(worst / 60.0, Is.LessThanOrEqualTo(ToleranceArcmin));
        }

        [Test]
        public void UsnoSummary()
        {
            var worst = new double[NavStars.Count];
            int n = 0;
            double sum = 0.0, all = 0.0;
            foreach (UsnoCase c in UsnoCases())
            {
                double err = UsnoError(c, out _, out _);
                if (err > worst[c.Index]) worst[c.Index] = err;
                if (err > all) all = err;
                sum += err;
                n++;
            }
            var order = new int[NavStars.Count];
            for (int i = 0; i < order.Length; i++) order[i] = i;
            Array.Sort(order, (a, b) => worst[b].CompareTo(worst[a]));
            Console.WriteLine("USNO star places: " + n + " rows, worst " + all.ToString("F3", Inv) + "\", mean "
                + (sum / n).ToString("F3", Inv) + "\"");
            for (int k = 0; k < NavStars.Count; k++)
                Console.WriteLine("  " + order[k] + " " + NavStars.Names[order[k]] + " " + worst[order[k]].ToString("F3", Inv) + "\"");
            Assert.That(n, Is.EqualTo(1019)); // star rows (nav_star_number set, or POLARIS) in usno_celnav.tsv
            Assert.That(all / 60.0, Is.LessThanOrEqualTo(ToleranceArcmin));
        }

        // ---- Printed Nautical Almanac (Bowditch excerpts) ----

        struct PrintedCase
        {
            public string Edition, Date, Name;
            public int Index;
            public bool IsSha;
            public double Arcmin; // printed value in arcminutes (Dec signed)
            public string Printed;
        }

        // Abbreviations used on the printed pages -> USNO service names (NavStars.Names).
        static readonly Dictionary<string, string> PrintedAlias = new Dictionary<string, string>
        {
            { "Rigil Kent.", "Rigil Kentaurus" },
            { "Kaus Aust.", "Kaus Australis" },
            { "Zuben'ubi", "Zubenelgenubi" },
            { "Al Na'ir", "Alnair" },
        };

        static double ParsePrinted(string s, bool isSha)
        {
            s = s.Trim();
            double sign = 1.0;
            if (!isSha)
            {
                if (s[0] == 'S') sign = -1.0;
                else if (s[0] != 'N') throw new FormatException("Dec without N/S: " + s);
                s = s.Substring(1).Trim();
            }
            string[] p = s.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return sign * (double.Parse(p[0], Inv) * 60.0 + double.Parse(p[1], Inv));
        }

        static List<PrintedCase> PrintedCases()
        {
            var list = new List<PrintedCase>();
            foreach (string[] r in Tsv.ReadRows(FixturePath.Of("bowditch_almanac_excerpts.tsv")))
            {
                if (r[0] == "edition" || (r[5] != "SHA" && r[5] != "Dec")) continue;
                string name = PrintedAlias.TryGetValue(r[4], out string a) ? a : r[4];
                int idx = NavStars.IndexOf(name);
                if (idx < 0) continue; // Sun, Moon, planets
                bool isSha = r[5] == "SHA";
                list.Add(new PrintedCase
                {
                    Edition = r[0], Date = r[2], Name = r[4], Index = idx, IsSha = isSha,
                    Arcmin = ParsePrinted(r[6], isSha), Printed = r[6],
                });
            }
            return list;
        }

        /// <summary>
        /// Instant the printed value refers to. Daily pages (yyyy-MM-dd, the fixture gives the middle day of the
        /// three-day page): 0h UT of that day. Monthly star table (yyyy-MM): the middle of the month, halfway
        /// between 0h UT on the 1st and 0h UT on the 1st of the next month (the Almanac does not state the instant;
        /// <see cref="PrintedSummary"/> also reports the fit at 0h on the 1st).
        /// </summary>
        static double PrintedUt(string date, bool firstOfMonth)
        {
            int y = int.Parse(date.Substring(0, 4), Inv), m = int.Parse(date.Substring(5, 2), Inv);
            if (date.Length == 10) return UtTime.FromCalendar(y, m, int.Parse(date.Substring(8, 2), Inv), 0, 0, 0);
            double a = UtTime.FromCalendar(y, m, 1, 0, 0, 0);
            if (firstOfMonth) return a;
            double b = m == 12 ? UtTime.FromCalendar(y + 1, 1, 1, 0, 0, 0) : UtTime.FromCalendar(y, m + 1, 1, 0, 0, 0);
            return 0.5 * (a + b);
        }

        static double OursArcmin(in PrintedCase c, bool firstOfMonth)
        {
            Almanac.Star(c.Index, PrintedUt(c.Date, firstOfMonth), out double sha, out double dec);
            return c.IsSha ? sha * 60.0 : dec * 60.0;
        }

        [Test]
        public void MatchesPrintedAlmanac()
        {
            List<PrintedCase> cases = PrintedCases();
            double worst = 0.0;
            foreach (PrintedCase c in cases)
            {
                double ours = OursArcmin(c, false);
                double diff = c.IsSha ? Angles.Norm180((ours - c.Arcmin) / 60.0) * 60.0 : ours - c.Arcmin;
                worst = Math.Max(worst, Math.Abs(diff));
                Assert.That(Math.Abs(diff), Is.LessThanOrEqualTo(ToleranceArcmin),
                    c.Edition + " " + c.Date + " " + c.Name + (c.IsSha ? " SHA " : " Dec ") + c.Printed);
            }
            Console.WriteLine("Printed Almanac star values: " + cases.Count + " cases, worst |ours - printed| "
                + worst.ToString("F3", Inv) + "'");
            Assert.That(cases.Count, Is.EqualTo(273 * 2)); // 57 stars x 3 daily pages + 17 stars x 6 months, SHA and Dec
        }

        [Test]
        public void PrintedSummary()
        {
            List<PrintedCase> cases = PrintedCases();
            foreach (bool first in new[] { false, true })
            {
                var groups = new SortedDictionary<string, int[]>(); // edition+period -> exact, 0.1', more
                var off = new List<string>();
                foreach (PrintedCase c in cases)
                {
                    if (first && c.Date.Length == 10) continue;
                    double ours = OursArcmin(c, first);
                    double rounded = Math.Round(ours * 10.0, MidpointRounding.AwayFromZero) / 10.0;
                    double diff = c.IsSha ? Angles.Norm180((rounded - c.Arcmin) / 60.0) * 60.0 : rounded - c.Arcmin;
                    int tenths = (int)Math.Round(Math.Abs(diff) * 10.0);
                    string key = c.Date.Substring(0, 7);
                    if (!groups.TryGetValue(key, out int[] g)) groups[key] = g = new int[3];
                    g[Math.Min(tenths, 2)]++;
                    if (tenths >= 2 || (tenths == 1 && !first))
                        off.Add("    " + c.Date + " " + c.Name + (c.IsSha ? " SHA" : " Dec") + " printed " + c.Printed
                            + " ours " + (ours / 60.0 >= 0 ? "" : "-") + FormatDm(Math.Abs(ours)) + " (" + (diff >= 0 ? "+" : "") + diff.ToString("F1", Inv) + "')");
                }
                Console.WriteLine(first ? "Monthly table compared at 0h UT on the 1st:" : "Compared at the middle day / middle of month:");
                int[] tot = new int[3];
                foreach (var kv in groups)
                {
                    Console.WriteLine("  " + kv.Key + ": exact " + kv.Value[0] + ", off 0.1' " + kv.Value[1] + ", more " + kv.Value[2]);
                    for (int i = 0; i < 3; i++) tot[i] += kv.Value[i];
                }
                Console.WriteLine("  total: exact " + tot[0] + ", off 0.1' " + tot[1] + ", more " + tot[2]);
                foreach (string s in off) Console.WriteLine(s);
            }
            Assert.That(cases.Count, Is.GreaterThan(0));
        }

        static string FormatDm(double arcmin)
        {
            int d = (int)Math.Floor(arcmin / 60.0);
            return d + " " + (arcmin - 60.0 * d).ToString("00.00", Inv);
        }
    }
}
