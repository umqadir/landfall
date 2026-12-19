using System;
using System.Collections.Generic;
using System.Globalization;
using NUnit.Framework;

namespace Landfall.Core.Tests
{
    /// <summary>
    /// Star columns of DailyPage (SHA and Dec of the 57 navigational stars) against the three daily pages reproduced in
    /// Bowditch (bowditch_almanac_excerpts.tsv rows with a full date; the monthly 173-star table rows are compared in
    /// StarPlaceTests). Display values are compared with the printed ones; the contract tolerance is 1.0′.
    /// </summary>
    public class DailyPageStarsTests
    {
        const double ToleranceArcmin = 1.0;

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // Abbreviations used on the printed pages -> USNO service names (NavStars.Names), as in StarPlaceTests.
        static readonly Dictionary<string, string> PrintedAlias = new Dictionary<string, string>
        {
            { "Rigil Kent.", "Rigil Kentaurus" },
            { "Kaus Aust.", "Kaus Australis" },
            { "Zuben'ubi", "Zubenelgenubi" },
            { "Al Na'ir", "Alnair" },
        };

        sealed class Case
        {
            public string Label, Date;
            public int Index;
            public bool IsSha;
            public double PrintedArcmin; // Dec signed
            public override string ToString() => Label;
        }

        static readonly Dictionary<string, DailyPage> pages = new Dictionary<string, DailyPage>();

        static DailyPage Page(string iso)
        {
            if (!pages.TryGetValue(iso, out DailyPage p))
            {
                p = DailyPage.Compute(int.Parse(iso.Substring(0, 4), Inv), int.Parse(iso.Substring(5, 2), Inv), int.Parse(iso.Substring(8, 2), Inv));
                pages.Add(iso, p);
            }
            return p;
        }

        static List<Case> cases;

        static List<Case> Cases()
        {
            if (cases != null) return cases;
            var list = new List<Case>();
            foreach (string[] r in Tsv.ReadRows(FixturePath.Of("bowditch_almanac_excerpts.tsv")))
            {
                if (r[0] == "edition" || r[2].Length != 10 || (r[5] != "SHA" && r[5] != "Dec")) continue;
                string name = PrintedAlias.TryGetValue(r[4], out string a) ? a : r[4];
                int idx = NavStars.IndexOf(name);
                if (idx < 0) continue; // planets' SHA rows
                bool isSha = r[5] == "SHA";
                list.Add(new Case
                {
                    Label = r[1] + " " + r[2] + " " + r[4] + " " + r[5] + " [" + r[6] + "]",
                    Date = r[2], Index = idx, IsSha = isSha, PrintedArcmin = ParsePrinted(r[6], isSha),
                });
            }
            return cases = list;
        }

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

        /// <summary>Signed difference, arcmin, of a value in degrees from the printed one (SHA wrapped).</summary>
        static double Diff(in Case c, double deg) =>
            c.IsSha ? Angles.Norm180(deg - c.PrintedArcmin / 60.0) * 60.0 : deg * 60.0 - c.PrintedArcmin;

        static double Display(in Case c) => c.IsSha ? Page(c.Date).StarShaDisplay[c.Index] : Page(c.Date).StarDecDisplay[c.Index];

        static double Exact(in Case c) => c.IsSha ? Page(c.Date).StarSha[c.Index] : Page(c.Date).StarDec[c.Index];

        static IEnumerable<object> AllCases()
        {
            foreach (Case c in Cases()) yield return c;
        }

        [TestCaseSource(nameof(AllCases))]
        public void DisplayMatchesPrinted(object o)
        {
            var c = (Case)o;
            Assert.That(Math.Abs(Diff(c, Display(c))), Is.LessThanOrEqualTo(ToleranceArcmin), c.Label);
        }

        [Test]
        public void Summary()
        {
            Console.WriteLine("DailyPage star display values vs printed daily pages (StarListDayFraction = "
                + DailyPage.StarListDayFraction + "): exact / off 0.1' / more, worst |exact - printed|.");
            foreach (double frac in new[] { DailyPage.StarListDayFraction, 0.0 })
            {
                int exact = 0, one = 0, more = 0;
                double worst = 0.0;
                string at = "";
                foreach (Case c in Cases())
                {
                    double deg;
                    if (frac == DailyPage.StarListDayFraction) deg = Display(c);
                    else
                    {
                        Almanac.Star(c.Index, Page(c.Date).Ut0 + frac, out double sha, out double dec);
                        deg = c.IsSha ? AlmanacRounding.Gha(sha) : AlmanacRounding.Dec(dec);
                    }
                    long tenths = (long)Math.Round(Math.Abs(Diff(c, deg)) * 10.0);
                    if (tenths == 0) exact++; else if (tenths == 1) one++; else more++;
                    if (frac == DailyPage.StarListDayFraction)
                    {
                        double e = Math.Abs(Diff(c, Exact(c)));
                        if (e >= worst) { worst = e; at = c.Label; }
                        if (tenths >= 1) Console.WriteLine("    off " + tenths + " x 0.1': " + c.Label + " ours exact " + Diff(c, Exact(c)).ToString("+0.000;-0.000", Inv) + "'");
                    }
                }
                Console.WriteLine("  at " + (frac * 24.0).ToString("F0", Inv) + "h UT of the middle day: n=" + Cases().Count + " exact " + exact + " off 0.1' " + one + " more " + more
                    + (frac == DailyPage.StarListDayFraction ? "; worst |exact - printed| " + worst.ToString("F3", Inv) + "' at " + at : " (comparison only)"));
            }
            Assert.That(Cases().Count, Is.EqualTo(57 * 3 * 2));
            foreach (Case c in Cases()) Assert.That(Math.Abs(Diff(c, Display(c))), Is.LessThanOrEqualTo(ToleranceArcmin), c.Label);
        }

        /// <summary>Every star slot is filled and each display value is the Almanac rounding of the exact value.</summary>
        [Test]
        public void AllStarSlotsFilledAndRounded()
        {
            DailyPage p = DailyPage.Compute(2024, 6, 2);
            for (int i = 0; i < DailyPage.StarCount; i++)
            {
                Assert.That(double.IsNaN(p.StarSha[i]) || double.IsNaN(p.StarDec[i]), Is.False, "star " + i);
                Assert.That(p.StarShaDisplay[i], Is.EqualTo(AlmanacRounding.Gha(p.StarSha[i])));
                Assert.That(p.StarDecDisplay[i], Is.EqualTo(AlmanacRounding.Dec(p.StarDec[i])));
                Almanac.Star(i, p.Ut0 + DailyPage.StarListDayFraction, out double sha, out double dec);
                Assert.That(p.StarSha[i], Is.EqualTo(sha));
                Assert.That(p.StarDec[i], Is.EqualTo(dec));
            }
        }
    }
}
