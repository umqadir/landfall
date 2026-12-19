using System;
using System.Collections.Generic;
using System.Globalization;
using NUnit.Framework;

namespace Landfall.Core.Tests
{
    /// <summary>DailyPage against Nautical Almanac daily-page values reproduced in Bowditch (bowditch_almanac_excerpts.tsv).</summary>
    public class DailyPageTests
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>One printed value with our computed counterpart, both in the comparison unit.</summary>
        sealed class Case
        {
            public string Label, Group;
            public double Printed, Ours, Exact;  // in `Unit`s (exact = unrounded value)
            public double Unit;                  // size of one printed last digit, in the same units as Printed
            public double Tolerance;             // assertion tolerance, same units
            public string UnitName;

            /// <summary>Difference of our display value from the printed value, in printed last-digit units.</summary>
            public long Units => (long)Math.Round((Ours - Printed) / Unit, MidpointRounding.AwayFromZero);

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

        static bool TryBody(string name, out NavBody body)
        {
            switch (name)
            {
                case "Sun": body = NavBody.Sun; return true;
                case "Moon": body = NavBody.Moon; return true;
                case "Venus": body = NavBody.Venus; return true;
                case "Mars": body = NavBody.Mars; return true;
                case "Jupiter": body = NavBody.Jupiter; return true;
                case "Saturn": body = NavBody.Saturn; return true;
                default: body = NavBody.Sun; return false;
            }
        }

        static double D(string s) => double.Parse(s, Inv);

        /// <summary>"233 14.4" → degrees.</summary>
        static double DegMin(string s)
        {
            string[] t = s.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return D(t[0]) + D(t[1]) / 60.0;
        }

        /// <summary>"hh mm" or "h m.m" → hours.</summary>
        static double HoursMinutes(string s) => DegMin(s);

        static List<Case> cases;

        /// <summary>
        /// Builds cases from the fixture. Dec follows the Almanac's printing convention as transcribed: a full value
        /// "N 9 30.5"/"N14 31.2", degrees without hemisphere "9 59.9", or minutes only "31.6"; omitted parts carry
        /// from the previous Dec of the same body, date and page.
        /// </summary>
        static List<Case> Cases()
        {
            if (cases != null) return cases;
            var list = new List<Case>();
            var hemi = new Dictionary<string, char>();
            var degs = new Dictionary<string, int>();
            foreach (string[] r in Tsv.ReadRows(FixturePath.Of("bowditch_almanac_excerpts.tsv")))
            {
                if (r[0] == "edition") continue;
                string date = r[2], hourText = r[3], bodyName = r[4], q = r[5], v = r[6].Trim();
                if (date.Length != 10) continue; // Polaris table and star magnitude rows: not daily-page values
                bool isAries = bodyName == "Aries";
                if (!isAries && !TryBody(bodyName, out NavBody body0)) continue; // stars: SHA/Dec belong to Almanac.Star
                if (q == "age") continue; // Moon's age is not computed
                DailyPage page = Page(date);
                int h = hourText.Length > 0 ? int.Parse(hourText, Inv) : -1;
                string label = r[1] + " " + date + (h >= 0 ? " " + hourText + "h" : "") + " " + bodyName + " " + q + " [" + v + "]";
                var c = new Case { Label = label };

                if (isAries)
                {
                    if (q == "GHA") Angle(c, "Aries GHA", page.GhaAriesDisplay[h], page.GhaAries[h], DegMin(v), true);
                    else if (q == "mer_pass") Time(c, "Aries mer pass", page.AriesMerPassDisplay, page.AriesMerPassHours, HoursMinutes(v), 0.1);
                    else throw new FormatException(label);
                    list.Add(c);
                    continue;
                }

                TryBody(bodyName, out NavBody body);
                DailyPageBody col = page.Body(body);
                bool moon = body == NavBody.Moon;
                string g = bodyName + " ";
                switch (q)
                {
                    case "GHA":
                        Angle(c, g + "GHA", col.GhaDisplay[h], col.Gha[h], DegMin(v), true);
                        break;
                    case "SHA":
                        Angle(c, g + "SHA", col.ShaDisplay, col.Sha, DegMin(v), true);
                        break;
                    case "Dec":
                    {
                        string key = r[1] + date + bodyName;
                        string rest = v;
                        if (rest[0] == 'N' || rest[0] == 'S') { hemi[key] = rest[0]; rest = rest.Substring(1).Trim(); }
                        string[] t = rest.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                        if (t.Length == 2) degs[key] = int.Parse(t[0], Inv);
                        if (!hemi.ContainsKey(key) || !degs.ContainsKey(key)) throw new FormatException("Dec without carried part: " + label);
                        double dec = degs[key] + D(t[t.Length - 1]) / 60.0;
                        if (hemi[key] == 'S') dec = -dec;
                        Angle(c, g + "Dec", col.DecDisplay[h], col.Dec[h], dec, false);
                        break;
                    }
                    case "v":
                        if (moon) Arcmin(c, g + "v", col.VDisplay[h], col.VArcmin[h], D(v));
                        else Arcmin(c, g + "v", col.MeanVDisplay, col.MeanVArcmin, D(v));
                        break;
                    case "d":
                        if (moon) Arcmin(c, g + "d", col.DDisplay[h], Math.Abs(col.DArcmin[h]), D(v));
                        else Arcmin(c, g + "d", col.MeanDDisplay, Math.Abs(col.MeanDArcmin), D(v));
                        break;
                    case "HP":
                        Arcmin(c, g + "HP", col.HpDisplay[h], col.HpArcmin[h], D(v));
                        break;
                    case "SD":
                        Arcmin(c, g + "SD", col.SdDisplay, col.SdArcmin, D(v));
                        break;
                    case "mag":
                        c.Group = "planet mag"; c.UnitName = "0.1 mag"; c.Unit = 0.1; c.Tolerance = 0.1;
                        c.Ours = col.MagnitudeDisplay; c.Exact = col.Magnitude; c.Printed = D(v);
                        break;
                    case "mer_pass":
                        Time(c, (body == NavBody.Sun ? "Sun" : "planet") + " mer pass", col.MerPassDisplay, col.MerPassHours, HoursMinutes(v), 1.0);
                        break;
                    case "mer_pass_upper":
                        Time(c, "Moon mer pass", page.MoonMerPassUpperDisplay, page.MoonMerPassUpperHours, HoursMinutes(v), 1.0);
                        break;
                    case "mer_pass_lower":
                        Time(c, "Moon mer pass", page.MoonMerPassLowerDisplay, page.MoonMerPassLowerHours, HoursMinutes(v), 1.0);
                        break;
                    case "eqn_of_time_00h":
                    case "eqn_of_time_12h":
                    {
                        // Printed "mm ss", unsigned (the sign is shown by shading, not transcribed). Compare in seconds.
                        bool noon = q.EndsWith("12h");
                        double disp = noon ? page.EquationOfTime12hDisplay : page.EquationOfTime00hDisplay;
                        double exact = Math.Abs(noon ? page.EquationOfTime12hMin : page.EquationOfTime00hMin);
                        c.Group = "Sun eqn of time"; c.UnitName = "s"; c.Unit = 1.0; c.Tolerance = 1.0;
                        c.Ours = disp * 60.0; c.Exact = exact * 60.0; c.Printed = DegMin(v) * 60.0;
                        break;
                    }
                    default:
                        throw new FormatException("unhandled quantity: " + label);
                }
                list.Add(c);
            }
            return cases = list;
        }

        // Angles (GHA/SHA/Dec) compare in arcminutes; tolerance is the contract's 1.0′ for ephemeris quantities.
        static void Angle(Case c, string group, double oursDeg, double exactDeg, double printedDeg, bool wrap)
        {
            c.Group = group; c.UnitName = "0.1'"; c.Unit = 0.1; c.Tolerance = 1.0;
            c.Printed = 0.0;
            c.Ours = (wrap ? Angles.Norm180(oursDeg - printedDeg) : oursDeg - printedDeg) * 60.0;
            c.Exact = (wrap ? Angles.Norm180(exactDeg - printedDeg) : exactDeg - printedDeg) * 60.0;
        }

        // v, d, HP, SD in arcmin. Tolerance: one printed unit (0.1′), i.e. the value agrees up to rounding.
        static void Arcmin(Case c, string group, double ours, double exact, double printed)
        {
            c.Group = group; c.UnitName = "0.1'"; c.Unit = 0.1; c.Tolerance = 0.1;
            c.Ours = ours; c.Exact = exact; c.Printed = printed;
        }

        // Times compare in minutes; tolerance one printed unit (1 min, or 0.1 min for Aries).
        static void Time(Case c, string group, double oursHours, double exactHours, double printedHours, double unitMin)
        {
            c.Group = group; c.UnitName = unitMin == 1.0 ? "1 min" : "0.1 min"; c.Unit = unitMin; c.Tolerance = unitMin;
            c.Ours = oursHours * 60.0; c.Exact = exactHours * 60.0; c.Printed = printedHours * 60.0;
        }

        static IEnumerable<object> AllCases()
        {
            foreach (Case c in Cases()) yield return c;
        }

        [TestCaseSource(nameof(AllCases))]
        public void MatchesPrintedAlmanac(object o)
        {
            var c = (Case)o;
            Assert.That(Math.Abs(c.Ours - c.Printed), Is.LessThanOrEqualTo(c.Tolerance + 1e-9),
                c.Group + ": ours " + c.Ours.ToString("F2", Inv) + " printed " + c.Printed.ToString("F2", Inv));
        }

        [Test]
        public void PrintedAlmanacSummary()
        {
            var groups = new List<string>();
            foreach (Case c in Cases()) if (!groups.Contains(c.Group)) groups.Add(c.Group);
            Console.WriteLine("DailyPage display values vs printed Nautical Almanac (Bowditch excerpts).");
            Console.WriteLine("Counts of |ours - printed| in printed last-digit units: 0 / 1 / >1; unrounded (exact) minus printed, in units of the comparison (arcmin, mag, min, s).");
            int n0 = 0, n1 = 0, nMore = 0;
            foreach (string g in groups)
            {
                int a = 0, b = 0, m = 0;
                double worstExact = 0.0, sumSigned = 0.0;
                string worstAt = "", unit = "";
                foreach (Case c in Cases())
                {
                    if (c.Group != g) continue;
                    unit = c.UnitName;
                    long u = Math.Abs(c.Units);
                    if (u == 0) a++; else if (u == 1) b++; else m++;
                    sumSigned += c.Exact - c.Printed;
                    double e = Math.Abs(c.Exact - c.Printed);
                    if (e >= worstExact) { worstExact = e; worstAt = c.Label; }
                    if (u > 1) Console.WriteLine("    off by " + u + " x " + unit + ": " + c.Label + " ours " + c.Ours.ToString("F2", Inv));
                }
                n0 += a; n1 += b; nMore += m;
                Console.WriteLine("  " + g.PadRight(16) + " n=" + (a + b + m).ToString().PadLeft(3) + "  exact " + a.ToString().PadLeft(3)
                    + "  off1 " + b.ToString().PadLeft(3) + "  more " + m.ToString().PadLeft(2) + "  (unit " + unit + ")  exact-printed: mean "
                    + (sumSigned / (a + b + m)).ToString("+0.000;-0.000", Inv) + ", worst " + worstExact.ToString("F3", Inv) + " at " + worstAt);
            }
            Console.WriteLine("  ALL n=" + (n0 + n1 + nMore) + " exact " + n0 + " off1 " + n1 + " more " + nMore);
            foreach (Case c in Cases())
                Assert.That(Math.Abs(c.Ours - c.Printed), Is.LessThanOrEqualTo(c.Tolerance + 1e-9), c.Label);
        }
    }
}
