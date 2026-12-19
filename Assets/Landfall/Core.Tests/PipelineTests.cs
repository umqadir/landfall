using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace Landfall.Core.Tests
{
    /// <summary>
    /// Full pipelines on real published sights, with our own ephemeris and no almanac lookups: date and UT → GHA/Dec
    /// (Almanac), Hs → Ho (Corrections.Reduce with our HP/SD), Hc/Zn at the printed assumed position (Sky), intercept,
    /// and for the fix examples the fix (PositionFix). Compared with every printed GHA, GHA Aries, SHA, Dec, LHA, Ho,
    /// Hc, Zn, intercept and fix in bowditch_sights.tsv (Bowditch 2002 and 2024) and almanac_procedure_examples.tsv
    /// (Nautical Almanac 2019).
    /// Tolerances (full pipelines): 1.0′ for every angle and intercept; Zn 0.5° (the sources print Zn to
    /// 0.1° from Pub. 229 interpolation); fix position 1.0′ in latitude and in longitude × cos lat.
    /// Printed values that disagree with the same source's own other numbers are kept and reported as KNOWN-INCONSISTENT
    /// with the evidence (see <see cref="Known"/>); they are measured and printed, not asserted.
    /// Assumptions, stated: an example that prints a date but no time is evaluated at 12h UT of that date (only the Sun's
    /// SD and a planet's HP depend on it, by &lt; 0.01′ over the day); "about GMT 0800" is 08:00; Moon sights with no
    /// position use OB = 0 (latitude 0), as the Almanac's own example 9 ignores OB; a printed Dec without hemisphere
    /// takes the sign of ours; a printed longitude without hemisphere takes the hemisphere stated in its note.
    /// Artificial-horizon sights: ha = (Hs + IC)/2, no dip; bubble-sextant sights: no dip (Bowditch 2024 vol. II 616).
    /// </summary>
    public class PipelineTests
    {
        const double TolArcmin = 1.0;
        const double TolZnDeg = 0.5;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // ================================================================ comparison records

        public sealed class Cmp
        {
            public string Id, Qty, BodyType, Detail, Known;
            public double Err, Tol;
            public string Unit; // "arcmin", "deg", "nm"
            public bool Pass => Err <= Tol;
            public override string ToString() =>
                Id + " " + Qty + " (" + BodyType + "): err " + Err.ToString("F3", Inv) + " " + Unit + " tol " + Tol.ToString("F1", Inv)
                + " " + Unit + "; " + Detail + (Known != null ? " [KNOWN-INCONSISTENT: " + Known + "]" : "");
        }

        /// <summary>
        /// Printed values that contradict the same source's other numbers, keyed "id|quantity|printed value".
        /// The evidence is quoted from the fixture's note column or derived from the source's own printed numbers.
        /// </summary>
        static readonly Dictionary<string, string> Known = new Dictionary<string, string>
        {
            // Bowditch 2024 vol. I art. 2010 (pp. 374-375), four-star fix.
            { "2024v1_2010_fix_canopus|Dec|52 53.1", "Table 2010a prints 52°53.1'; Table 2010b of the same example prints 52°42.6'S" },
            { "2024v1_2010_fix_regulus|Dec|11 35.1", "Table 2010a prints 11°35.1'; Table 2010b of the same example prints 11°50.9'N" },
            { "2024v1_2010_fix_procyon|Dec|5 51.6", "Table 2010a prints 5°51.6'; Table 2010b of the same example prints 5°09.8'N" },
            { "2024v1_2010_fix_procyon|SHA|265 04.8", "Table 2010b's SHA row repeats its GHA Star 265°04.8'; Table 2010a prints SHA 244°51.6'" },
            { "2024v1_2010_fix_procyon|GHA Aries|11 17.0 + 8 56.2", "Procyon: Bowditch's GHA Aries increment 8°56.2' is the increment for 35m39s, but both Table 2010a and 2010b print UTC 08h35m59s (increment 9°01.2'); GHA, LHA, AP, Hc and intercept follow from it" },
            { "2024v1_2010_fix_procyon|GHA|265 04.8", "Procyon: Bowditch's GHA Aries increment 8°56.2' is the increment for 35m39s, but both Table 2010a and 2010b print UTC 08h35m59s (increment 9°01.2'); the printed GHA is 11°17.0' + 8°56.2' + 244°51.6'" },
            { "2024v1_2010_fix_procyon|LHA|033 00.0", "Procyon: Bowditch's GHA Aries increment 8°56.2' is the increment for 35m39s, but both Table 2010a and 2010b print UTC 08h35m59s (increment 9°01.2'); the AP longitude was chosen to make that LHA whole" },
            { "2024v1_2010_fix_procyon|Hc|34 50.6", "Procyon: Bowditch's GHA Aries increment 8°56.2' is the increment for 35m39s, but both Table 2010a and 2010b print UTC 08h35m59s (increment 9°01.2'); the printed Hc is exactly Hc at the printed LHA 33°00.0', lat 41°S, Dec 5°09.8'N (Almanac formula: 34°50.63')" },
            { "2024v1_2010_fix_procyon|Intercept|-1.2", "Procyon: Bowditch's GHA Aries increment 8°56.2' is the increment for 35m39s, but both Table 2010a and 2010b print UTC 08h35m59s (increment 9°01.2'); the intercept inherits the 5' LHA error" },
            { "2024v1_2010_fix_meta|Fix lat|40 42'S", "answer text (40°42'S, '1724 fix') and Figure 2010 ('1742 R. Fix', 40°47'S) disagree by 5'; the fix from Bowditch's own printed LOPs is 40°47.1'S 128°13.3'E, and ours with Procyon's GHA taken at the misprinted 08h35m39s is 40°47.0'S 128°13.2'E (both printed by the test): the figure follows the Procyon GHA Aries misprint" },
            { "2024v1_2010_fix_meta|Fix lat|40 47S", "the fix from Bowditch's own printed LOPs is 40°47.1'S 128°13.3'E, and ours with Procyon's GHA taken at the misprinted 08h35m39s is 40°47.0'S 128°13.2'E (both printed by the test): the figure follows the Procyon GHA Aries misprint" },
            { "2024v1_2010_fix_meta|Fix lon|128 13.5E", "answer text and Figure 2010 (128°13'E) disagree; the fix from Bowditch's own printed LOPs is 40°47.1'S 128°13.3'E, and ours with Procyon's GHA taken at the misprinted 08h35m39s is 40°47.0'S 128°13.2'E (both printed by the test): the figure follows the Procyon GHA Aries misprint" },
            // Bowditch 2024 vol. I art. 2011 (pp. 376-377), high-altitude Sun running fix.
            { "2024v1_2011_ex_high_alt_sun|GHA|49 22.0|15h15m03s", "the text prints the first sight at 15h15m15s, Table 2011 at 15h15m03s; the printed GHA 49°22.0' is the Sun's GHA at 15h15m15s (compared separately, within tolerance)" },
            { "2024v1_2011_ex_high_alt_sun|Fix lat|20 25.6N", "the printed fix (answer and Figure 2011) lies 111.5 nm from the printed GP 1 (radius 110.8 nm) but 119.8 nm from the printed GP 2 (radius 137.2 nm): it is not on the second circle (distances printed by the test)" },
            { "2024v1_2011_ex_high_alt_sun|Fix lon|50 21.1W", "the printed fix (answer and Figure 2011) lies 111.5 nm from the printed GP 1 (radius 110.8 nm) but 119.8 nm from the printed GP 2 (radius 137.2 nm): it is not on the second circle (distances printed by the test)" },
            // Bowditch 2024 vol. II p. 273, problem 622d (answers only, no worked solution printed).
            { "2024v2_625_622d_moon_ll_na|Ho|1 06.0", "inputs Hs 0°24.4', IC +3.2', 22 ft give ha 0°23.1'; the Almanac Moon table (almanac_moon.tsv, 0-4° column) gives main +38.8' and L(HP 59.6') +7.4', so Ho = 1°09.3' before the A4 term, which is about -0.7' at 4 °C/1014 hPa (our chain: 1°08.6'); the printed 1°06.0' (and 1°06.1' by Tables 27/28) is 2.5' lower" },
            { "2024v2_625_622d_moon_ll_tables|Ho|1 06.1", "same sight as 622d (1): the Almanac tables at the printed inputs give about 1°08.6'; the two printed answers agree with each other, not with the tables" },
        };

        /// <summary>Fix longitude compared as a distance: the longitude error times cos latitude, in arcminutes.</summary>
        static void AddFixLon(List<Cmp> list, string id, string bodyType, in FixResult f, string printedText, string note)
        {
            double p = printedText.IndexOfAny(new[] { 'E', 'W', 'N', 'S', ' ' }) >= 0 ? SrFixtures.Angle(printedText) : SrFixtures.Num(printedText);
            Add(list, id, "Fix lon", bodyType, p + Angles.Norm180(f.LonDeg - p) * Angles.Cosd(f.LatDeg), p, printedText, "arcmin",
                "ours " + F(f.LonDeg, "F4") + " x cos lat; " + note);
        }

        static string F(double v, string fmt = "F3") => v.ToString(fmt, Inv);

        static void Add(List<Cmp> list, string id, string qty, string bodyType, double ours, double printed, string printedText,
                        string unit = "arcmin", string note = "", string tag = "")
        {
            double err, tol;
            if (unit == "deg") { err = Math.Abs(Angles.Norm180(ours - printed)); tol = TolZnDeg; }
            else if (unit == "nm") { err = Math.Abs(ours - printed); tol = TolArcmin; }
            else { err = Math.Abs(Angles.Norm180(ours - printed)) * 60.0; tol = TolArcmin; }
            string key = id + "|" + qty + "|" + printedText + (tag.Length > 0 ? "|" + tag : "");
            list.Add(new Cmp
            {
                Id = id, Qty = qty, BodyType = bodyType, Err = err, Tol = tol, Unit = unit,
                Detail = "ours " + F(ours, "F4") + " printed '" + printedText + "'" + (note.Length > 0 ? " (" + note + ")" : ""),
                Known = Known.TryGetValue(key, out string ev) ? ev : null,
            });
        }

        // ================================================================ Bowditch parsing

        static Dictionary<string, Dictionary<string, List<string[]>>> bowditch;

        static Dictionary<string, Dictionary<string, List<string[]>>> Bowditch()
        {
            if (bowditch != null) return bowditch;
            var all = SrFixtures.Bowditch();
            // The four 2024 vol. I art. 2010 star rows share the meta row's date, height of eye and index correction.
            var meta = all["2024v1_2010_fix_meta"];
            foreach (string star in new[] { "canopus", "procyon", "regulus", "spica" })
            {
                var rec = all["2024v1_2010_fix_" + star];
                foreach (string k in new[] { "date", "height_of_eye", "index_correction" })
                    if (!rec.ContainsKey(k)) rec[k] = meta[k];
            }
            return bowditch = all;
        }

        static string First(Dictionary<string, List<string[]>> r, string key) =>
            r.TryGetValue(key, out var l) ? l[0][0] : null;

        static string FirstNote(Dictionary<string, List<string[]>> r, string key) =>
            r.TryGetValue(key, out var l) ? l[0][1] : "";

        static IEnumerable<string[]> All(Dictionary<string, List<string[]>> r, string key)
        {
            if (!r.TryGetValue(key, out var l)) yield break;
            var seen = new HashSet<string>();
            foreach (string[] v in l) if (seen.Add(v[0])) yield return v;
        }

        static readonly string[] Months =
            { "January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December" };

        static int Month(string name)
        {
            for (int i = 0; i < 12; i++) if (Months[i].StartsWith(name, StringComparison.OrdinalIgnoreCase) && name.Length >= 3) return i + 1;
            return 0;
        }

        /// <summary>"May 16, 1995", "16 May 1995", "June 2, 2024", "2019-08-09".</summary>
        static void ParseDate(string s, out int y, out int m, out int d)
        {
            var iso = Regex.Match(s, @"(\d{4})-(\d{2})-(\d{2})");
            if (iso.Success) { y = int.Parse(iso.Groups[1].Value); m = int.Parse(iso.Groups[2].Value); d = int.Parse(iso.Groups[3].Value); return; }
            var a = Regex.Match(s, @"([A-Za-z]+)\s+(\d{1,2}),?\s+(\d{4})");
            if (a.Success) { m = Month(a.Groups[1].Value); d = int.Parse(a.Groups[2].Value); y = int.Parse(a.Groups[3].Value); return; }
            var b = Regex.Match(s, @"(\d{1,2})\s+([A-Za-z]+)\s+(\d{4})");
            if (b.Success) { d = int.Parse(b.Groups[1].Value); m = Month(b.Groups[2].Value); y = int.Parse(b.Groups[3].Value); return; }
            throw new FormatException("date '" + s + "'");
        }

        /// <summary>Hours of a printed UT ("06-11-26", "8h41m55s", "June 2 08h41m55s", "1100", "about GMT 0800",
        /// "0326 May 31"); month/day when the string carries one (0 otherwise); approximate when it says "about".</summary>
        static bool TryParseTime(string s, out double hours, out int month, out int day, out bool approx)
        {
            month = 0; day = 0; approx = s.Contains("about");
            var md = Regex.Match(s, @"([A-Z][a-z]+)\s+(\d{1,2})");
            if (md.Success && Month(md.Groups[1].Value) > 0) { month = Month(md.Groups[1].Value); day = int.Parse(md.Groups[2].Value); }
            var h = Regex.Match(s, @"(\d+)h\s*(\d+)m\s*(\d+)s");
            if (h.Success) { hours = int.Parse(h.Groups[1].Value) + int.Parse(h.Groups[2].Value) / 60.0 + int.Parse(h.Groups[3].Value) / 3600.0; return true; }
            var dash = Regex.Match(s, @"^(\d{1,2})-(\d{2})-(\d{2})");
            if (dash.Success) { hours = int.Parse(dash.Groups[1].Value) + int.Parse(dash.Groups[2].Value) / 60.0 + int.Parse(dash.Groups[3].Value) / 3600.0; return true; }
            var hhmm = Regex.Match(s, @"\b(\d{2})(\d{2})\b");
            if (hhmm.Success) { hours = int.Parse(hhmm.Groups[1].Value) + int.Parse(hhmm.Groups[2].Value) / 60.0; return true; }
            hours = 0.0;
            return false;
        }

        static bool TryAngle(string s, out double deg)
        {
            deg = 0.0;
            if (s == null) return false;
            string t = s.Trim();
            if (t.Length == 0 || !char.IsDigit(t[t.Length - 1]) && !"NSEWT".Contains(t.Substring(t.Length - 1))) return false;
            if (!Regex.IsMatch(t, @"\d")) return false;
            try { deg = SrFixtures.Angle(t.Replace("(-)", "-").Replace("(+)", "")); return true; }
            catch (FormatException) { return false; }
        }

        static bool TryArcmin(string s, out double v)
        {
            v = 0.0;
            if (s == null) return false;
            string t = s.Replace("(-)", "-").Replace("(+)", "").Trim();
            return AltCorr.TryNum(t, out v);
        }

        /// <summary>Signed longitude: hemisphere letter, else the note's "west"/"east".</summary>
        static double Lon(string value, string note)
        {
            double v = SrFixtures.Angle(value);
            if (!SrFixtures.HasHemisphere(value) && note.IndexOf("west", StringComparison.OrdinalIgnoreCase) >= 0) v = -Math.Abs(v);
            return v;
        }

        static bool TryBodyOf(string name, out NavBody body, out int star)
        {
            star = -1;
            body = NavBody.Sun;
            if (name == null) return false;
            string w = name.Split(' ', '(')[0];
            switch (w)
            {
                case "Sun": body = NavBody.Sun; return true;
                case "Moon": body = NavBody.Moon; return true;
                case "Venus": body = NavBody.Venus; return true;
                case "Mars": body = NavBody.Mars; return true;
                case "Jupiter": body = NavBody.Jupiter; return true;
                case "Saturn": body = NavBody.Saturn; return true;
            }
            star = NavStars.IndexOf(name.Trim());
            if (star < 0) star = NavStars.IndexOf(w);
            return star >= 0;
        }

        static string BodyType(NavBody body, int star) =>
            star >= 0 ? "Star" : (body == NavBody.Sun ? "Sun" : body == NavBody.Moon ? "Moon" : body == NavBody.Venus ? "Venus" : "Planet");

        // ================================================================ which examples run

        /// <summary>Reason an example is not run, or null when it is.</summary>
        static string SkipReason(string id, Dictionary<string, List<string[]>> r)
        {
            string type = First(r, "sight_type") ?? "";
            if (id == "2024v1_2010_fix_meta") return "fix header; run as part of the four 2010 star sights and the fix";
            if (type == "polaris") return "Polaris latitude: covered by the Polaris/meridian worker";
            if (type == "meridian_passage") return "meridian passage / LAN / ex-meridian: covered by the Polaris/meridian worker";
            if (type == "time") return "time and arc conversion only: no body, no ephemeris step";
            if (type == "amplitude" || type == "azimuth") return "azimuth/amplitude from given Dec and LHA/latitude: no instant of observation";
            if (id.Contains("backsight")) return "back sight: a different procedure (altitude measured from the opposite horizon), not Corrections.Reduce";
            if (r.ContainsKey("distance_to_horizon_ref")) return "dip short of the horizon (Table 14, another ship's waterline at 1.4 nm): Corrections models the sea-horizon dip only";
            if (id.Contains("horizontal_angle")) return "horizontal sextant angle, not an altitude";
            if (id == "2024v2_710_ex_prime_vertical") return "approximate prime-vertical time and altitude from Table 20 (whole minutes, 0.1 deg): not a value at a stated instant";
            if (type == "other" || type == "fix") return "no instant of observation: sight-reduction, plotting or star-finder exercise on given Dec/LHA (covered by SightReductionTests/Pub229Tests)";
            if (!TryBodyOf(First(r, "body"), out NavBody body, out int star)) return "no navigational body";
            bool hasTime = First(r, "time_ut") != null;
            bool hasDate = First(r, "date") != null || First(r, "date_ut") != null;
            if (type == "almanac_lookup")
            {
                if (!hasTime) return "almanac excerpt without an instant (rise/set/twilight tables, interpolation of a printed Dec)";
                return null;
            }
            if (!hasDate && !hasTime) return "no date printed: Ho depends on no ephemeris quantity we could check (Ho-only; covered by CorrectionsTests)";
            if (body == NavBody.Moon && star < 0 && !hasTime) return "Moon sight without a time: HP unknown";
            if (First(r, "hs") == null) return "Hs not printed";
            return null;
        }

        static IEnumerable<TestCaseData> BowditchCases()
        {
            var all = Bowditch();
            var ids = new List<string>(all.Keys);
            ids.Sort(StringComparer.Ordinal);
            foreach (string id in ids)
                if (SkipReason(id, all[id]) == null) yield return new TestCaseData(id).SetName("Pipeline Bowditch " + id);
        }

        // ================================================================ one Bowditch example

        static List<Cmp> RunBowditch(string id)
        {
            var r = Bowditch()[id];
            var res = new List<Cmp>();
            TryBodyOf(First(r, "body"), out NavBody body, out int star);
            string bt = BodyType(body, star);
            string type = First(r, "sight_type");

            // --- instant (UT1 = printed GMT/UT)
            string dateText = First(r, "date_ut") ?? First(r, "date");
            ParseDate(dateText, out int y, out int mo, out int d);
            double hours = 12.0;
            string timeText = First(r, "time_ut");
            int m2 = 0, d2 = 0;
            bool hasTime = timeText != null && TryParseTime(timeText, out hours, out m2, out d2, out _);
            if (hasTime && m2 > 0) { mo = m2; d = d2; }
            if (!hasTime) hours = 12.0;
            double ut = UtTime.FromCalendar(y, mo, d, 0, 0, 0) + hours / 24.0;
            string when = y + "-" + mo + "-" + d + " " + F(hours, "F4") + "h" + (hasTime ? "" : " (no time printed: 12h assumed)");

            // --- our almanac quantities
            double ghaAries = Almanac.GhaAries(ut);
            double gha, dec, sha = double.NaN, hp = 0.0, sd = 0.0;
            if (star >= 0)
            {
                Almanac.Star(star, ut, out sha, out dec);
                gha = Angles.Norm360(ghaAries + sha);
            }
            else
            {
                BodyAlmanac b = Almanac.Body(body, ut);
                gha = b.Gha; dec = b.Dec; hp = b.HpArcmin; sd = b.SdArcmin;
            }

            // --- printed almanac values
            foreach (string[] v in All(r, "gha_total"))
                if (TryAngle(v[0], out double p) && !(First(r, "gha_minus_360") != null && TryAngle(First(r, "gha_minus_360"), out _)))
                    Add(res, id, "GHA", bt, gha, Angles.Norm360(p), v[0], "arcmin", when);
            foreach (string[] v in All(r, "gha_minus_360"))
                if (TryAngle(v[0], out double p)) Add(res, id, "GHA", bt, gha, Angles.Norm360(p), v[0], "arcmin", when);
            string ah = First(r, "gha_aries_hour"), ai = First(r, "gha_aries_increment");
            if (ah != null && ai != null && TryAngle(ah, out double ahv) && TryAngle(ai, out double aiv))
                Add(res, id, "GHA Aries", "Aries", ghaAries, Angles.Norm360(ahv + aiv), ah + " + " + ai, "arcmin", when);
            foreach (string[] v in All(r, "sha"))
                if (star >= 0 && TryAngle(v[0], out double p)) Add(res, id, "SHA", bt, sha, p, v[0], "arcmin", v[1]);
            foreach (string[] v in All(r, "dec_total"))
            {
                if (!TryAngle(v[0], out double p)) continue;
                string n = v[1];
                if (!SrFixtures.HasHemisphere(v[0])) { p = Math.Abs(p) * Math.Sign(dec); n = "no hemisphere printed; " + n; }
                Add(res, id, "Dec", bt, dec, p, v[0], "arcmin", n);
            }

            // --- position used for LHA / Hc
            string apLatText = First(r, "assumed_lat"), apLonText = First(r, "assumed_lon");
            string lonText = apLonText ?? First(r, "longitude") ?? First(r, "dr_lon");
            string lonNote = apLonText != null ? FirstNote(r, "assumed_lon") : (First(r, "longitude") != null ? FirstNote(r, "longitude") : FirstNote(r, "dr_lon"));
            double lonForLha = lonText != null ? Lon(lonText, lonNote) : double.NaN;
            if (!double.IsNaN(lonForLha))
                foreach (string[] v in All(r, "lha"))
                    if (TryAngle(v[0], out double p)) Add(res, id, "LHA", bt, SightReduction.Lha(gha, lonForLha), p, v[0], "arcmin", "lon " + lonText);

            if (type == "almanac_lookup") return res;

            // --- Hs → Ho
            double hs = AltCorr.DegMin(First(r, "hs"));
            double ic = 0.0;
            bool icFound = false;
            foreach (string[] v in All(r, "index_correction"))
                if (TryArcmin(v[0], out double icv)) { ic = icv; icFound = true; break; }
            if (!icFound && First(r, "index_error") != null)
            {
                var m = Regex.Match(First(r, "index_error"), @"([\d.]+)\s+(on|off) the arc");
                if (m.Success) ic = (m.Groups[2].Value == "off" ? 1.0 : -1.0) * double.Parse(m.Groups[1].Value, Inv);
            }
            string notes = FirstNote(r, "body") + " " + FirstNote(r, "limb") + " " + FirstNote(r, "index_error") + " " + First(r, "limb");
            bool artificial = notes.Contains("artificial horizon"), bubble = notes.Contains("bubble");
            double heightM = 0.0;
            if (First(r, "height_of_eye") != null)
            {
                double hv = AltCorr.Num(First(r, "height_of_eye").Split(' ')[0]);
                heightM = FirstNote(r, "height_of_eye").StartsWith("m") ? hv : hv * 0.3048;
            }
            double tC = Corrections.StandardTemperatureC, pH = Corrections.StandardPressureHpa;
            if (First(r, "temperature") != null)
            {
                double tv = AltCorr.Num(First(r, "temperature").Replace("(-)", "-"));
                tC = FirstNote(r, "temperature").StartsWith("F") ? (tv - 32.0) * 5.0 / 9.0 : tv;
            }
            if (First(r, "pressure") != null)
            {
                double pv = AltCorr.Num(First(r, "pressure"));
                pH = FirstNote(r, "pressure").StartsWith("mb") ? pv : pv * 33.8639;
            }
            string bodyText = First(r, "body") ?? "";
            string limbText = First(r, "limb") ?? "";
            Limb limb = limbText.StartsWith("lower") ? Limb.Lower : limbText.StartsWith("upper") ? Limb.Upper
                      : bodyText.Contains("UL") ? Limb.Upper : Limb.Center;

            double ie = -ic, hsEff = hs;
            if (artificial) { hsEff = (hs + ic / 60.0) / 2.0; ie = 0.0; heightM = 0.0; }
            if (bubble) heightM = 0.0;

            double apLat = apLatText != null ? SrFixtures.Angle(apLatText) : double.NaN;
            double apLon = apLonText != null ? Lon(apLonText, FirstNote(r, "assumed_lon")) : double.NaN;
            bool hasAp = !double.IsNaN(apLat) && !double.IsNaN(apLon);
            Horizontal at = default;
            if (hasAp)
            {
                var o = Observer.Standard(apLat, apLon, 0.0);
                at = star >= 0 ? Sky.Star(star, ut, o) : Sky.Body(body, ut, o);
            }

            SextantSight s;
            if (star >= 0) s = SextantSight.Star(hsEff, ie, heightM, tC, pH);
            else if (body == NavBody.Moon)
                s = SextantSight.Moon(hsEff, ie, heightM, limb, hp, hasAp ? apLat : 0.0, hasAp ? at.Zn : 0.0, tC, pH);
            else if (body == NavBody.Sun) s = new SextantSight(hsEff, ie, heightM, limb, hp, sd, tC, pH);
            else s = SextantSight.Planet(hsEff, ie, heightM, hp, tC, pH);
            double ho = Corrections.Reduce(s).Ho;
            string hoNote = "IC " + F(ic, "F1") + "', eye " + F(heightM, "F2") + " m, " + F(tC, "F1") + " C, " + F(pH, "F0") + " hPa, "
                            + limb + (artificial ? ", artificial horizon" : "") + (bubble ? ", bubble" : "") + "; " + when;
            foreach (string[] v in All(r, "ho")) Add(res, id, "Ho", bt, ho, AltCorr.DegMin(v[0]), v[0], "arcmin", hoNote);
            foreach (string[] v in All(r, "answer_ho")) Add(res, id, "Ho", bt, ho, AltCorr.DegMin(v[0]), v[0], "arcmin", hoNote);

            // --- Hc, Zn, intercept at the assumed position
            if (hasAp)
            {
                foreach (string[] v in All(r, "hc")) Add(res, id, "Hc", bt, at.Hc, SrFixtures.Angle(v[0]), v[0], "arcmin", "AP " + apLatText + " " + apLonText);
                foreach (string[] v in All(r, "zn")) Add(res, id, "Zn", bt, at.Zn, SrFixtures.Angle(v[0]), v[0], "deg", "AP " + apLatText + " " + apLonText);
                string ip = First(r, "intercept");
                if (ip != null)
                {
                    double mag = AltCorr.Num(ip);
                    string dir = (First(r, "intercept_dir") ?? "").ToLowerInvariant();
                    double sign;
                    if (dir.StartsWith("t")) sign = 1.0;
                    else if (dir.StartsWith("a")) sign = -1.0;
                    else sign = Math.Sign(AltCorr.DegMin(First(r, "ho")) - SrFixtures.Angle(First(r, "hc"))); // direction from printed ho - hc
                    Add(res, id, "Intercept", bt, (ho - at.Hc) * 60.0, sign * mag, (sign > 0 ? "+" : "-") + ip, "nm", dir.Length > 0 ? dir : "direction from printed ho - hc");
                }
            }
            return res;
        }

        [TestCaseSource(nameof(BowditchCases))]
        public void BowditchExample(string id) => AssertAll(RunBowditch(id));

        static void AssertAll(List<Cmp> list)
        {
            Assert.That(list.Count, Is.GreaterThan(0), "no printed value compared");
            var failures = new List<string>();
            foreach (Cmp c in list)
            {
                Console.WriteLine((c.Pass ? "ok    " : (c.Known != null ? "KNOWN " : "FAIL  ")) + c);
                if (c.Known == null && !c.Pass) failures.Add(c.ToString());
            }
            Assert.That(failures, Is.Empty);
        }

        // ================================================================ Bowditch fixes

        /// <summary>Bowditch 2024 vol. I art. 2010: four-star running fix, 20 kn on 315, DR 41°10′S 128°00′E at 1742 (ZD −9).</summary>
        static List<Cmp> RunBowditch2010Fix()
        {
            var meta = Bowditch()["2024v1_2010_fix_meta"];
            const string id = "2024v1_2010_fix_meta";
            var res = new List<Cmp>();
            string[] stars = { "spica", "regulus", "procyon", "canopus" };
            var sights = new Sight[4];
            ParseDate(First(meta, "date"), out int y, out int mo, out int d);
            double drLat = SrFixtures.Angle(First(meta, "dr_lat")), drLon = SrFixtures.Angle(First(meta, "dr_lon"));
            // 1742 zone time at 128 E (zone description -9) = 0842 UT.
            double fixUt = UtTime.FromCalendar(y, mo, d, 8, 42, 0);
            for (int i = 0; i < 4; i++)
            {
                var r = Bowditch()["2024v1_2010_fix_" + stars[i]];
                TryBodyOf(First(r, "body"), out _, out int star);
                TryParseTime(First(r, "time_ut"), out double h, out _, out _, out _);
                double ut = UtTime.FromCalendar(y, mo, d, 0, 0, 0) + h / 24.0;
                Almanac.Star(star, ut, out double sha, out double dec);
                double ic = AltCorr.Num(First(meta, "index_correction"));
                double ho = Corrections.Reduce(SextantSight.Star(AltCorr.DegMin(First(r, "hs")), -ic,
                    AltCorr.Num(First(meta, "height_of_eye")) * 0.3048)).Ho;
                sights[i] = new Sight(ut, Angles.Norm360(Almanac.GhaAries(ut) + sha), dec, ho);
            }
            FixResult f = PositionFix.LeastSquares(sights, 4, drLat, drLon, AltCorr.Num(First(meta, "course")),
                                                   AltCorr.Num(First(meta, "speed")), fixUt);
            string note = "our running fix at 0842 UT (1742 ZT), residual rms " + F(f.ResidualRmsNm, "F2") + " nm";
            PrintedLopFix(meta, stars, y, mo, d, drLat, drLon, fixUt);
            // Evidence: our fix again with Procyon's GHA taken at Bowditch's increment time 08h35m39s instead of 08h35m59s.
            var alt = (Sight[])sights.Clone();
            double sh = 20.0 / 86400.0;
            Almanac.Star(NavStars.IndexOf("Procyon"), alt[2].Ut - sh, out double shaP, out _);
            alt[2].GhaDeg = Angles.Norm360(Almanac.GhaAries(alt[2].Ut - sh) + shaP);
            FixResult fa = PositionFix.LeastSquares(alt, 4, drLat, drLon, AltCorr.Num(First(meta, "course")), AltCorr.Num(First(meta, "speed")), fixUt);
            Console.WriteLine("  evidence 2010: our fix " + F(f.LatDeg, "F4") + " " + F(f.LonDeg, "F4") + "; with Procyon's GHA at 08h35m39s "
                + F(fa.LatDeg, "F4") + " " + F(fa.LonDeg, "F4"));
            foreach (string pre in new[] { "fix_", "fig_fix_" })
            {
                string lat = First(meta, pre + "lat"), lon = First(meta, pre + "lon");
                Add(res, id, "Fix lat", "Star", f.LatDeg, SrFixtures.Angle(lat), lat, "arcmin", note + "; " + FirstNote(meta, pre + "lat"));
                AddFixLon(res, id, "Star", f, lon, note + "; " + FirstNote(meta, pre + "lon"));
            }
            return res;
        }

        /// <summary>
        /// Evidence only: the fix from Bowditch's own printed APs, Zn and intercepts (each AP advanced to the fix time on
        /// the course and speed, then the least-squares intersection of the LOPs in a local plane at the DR).
        /// </summary>
        static void PrintedLopFix(Dictionary<string, List<string[]>> meta, string[] stars, int y, int mo, int d,
                                  double drLat, double drLon, double fixUt)
        {
            double course = AltCorr.Num(First(meta, "course")), speed = AltCorr.Num(First(meta, "speed"));
            double a = 0, b = 0, c = 0, dd = 0, e = 0;
            double cosDr = Angles.Cosd(drLat);
            foreach (string st in stars)
            {
                var r = Bowditch()["2024v1_2010_fix_" + st];
                TryParseTime(First(r, "time_ut"), out double h, out _, out _, out _);
                double ut = UtTime.FromCalendar(y, mo, d, 0, 0, 0) + h / 24.0;
                double apLat = SrFixtures.Angle(First(r, "assumed_lat")), apLon = SrFixtures.Angle(First(r, "assumed_lon"));
                Sailings.Advance(apLat, apLon, course, speed * (fixUt - ut) * 24.0, out double la, out double lo);
                double zn = SrFixtures.Angle(First(r, "zn"));
                double p = AltCorr.Num(First(r, "intercept")) * (First(r, "intercept_dir") == "T" ? 1.0 : -1.0);
                double n0 = (la - drLat) * 60.0, e0 = Angles.Norm180(lo - drLon) * 60.0 * cosDr;
                double cz = Angles.Cosd(zn), sz = Angles.Sind(zn);
                double q = p + n0 * cz + e0 * sz;
                a += cz * cz; b += cz * sz; c += sz * sz; dd += q * cz; e += q * sz;
            }
            double g = a * c - b * b;
            double dn = (c * dd - b * e) / g, de = (a * e - b * dd) / g;
            Console.WriteLine("  evidence 2010: fix from Bowditch's printed LOPs advanced to 1742: lat " + F(drLat + dn / 60.0, "F4")
                + " lon " + F(drLon + de / 60.0 / cosDr, "F4"));
        }

        /// <summary>Bowditch 2024 vol. I art. 2011: two high-altitude Sun sights, 18 kn on 127, running fix at 1224 (ZD +3).</summary>
        static List<Cmp> RunBowditch2011Fix()
        {
            const string id = "2024v1_2011_ex_high_alt_sun";
            var r = Bowditch()[id];
            var res = new List<Cmp>();
            ParseDate(First(r, "date"), out int y, out int mo, out int d);
            double heightM = AltCorr.Num(First(r, "height_of_eye")) * 0.3048;
            double fixUt = UtTime.FromCalendar(y, mo, d, 15, 24, 0); // 1224 zone time at 50 W (ZD +3)
            var sights = new Sight[2];
            string[] tKeys = { "time_ut", "time_ut_2" }, hKeys = { "hs", "hs_2" }, hoKeys = { "ho", "ho_2" }, gKeys = { "gha_total", "gha_total_2" };
            for (int i = 0; i < 2; i++)
            {
                int j = 0;
                foreach (string[] tv in All(r, tKeys[i]))
                {
                    TryParseTime(tv[0], out double h, out _, out _, out _);
                    double ut = UtTime.FromCalendar(y, mo, d, 0, 0, 0) + h / 24.0;
                    BodyAlmanac b = Almanac.Body(NavBody.Sun, ut);
                    double ho = Corrections.Reduce(new SextantSight(AltCorr.DegMin(First(r, hKeys[i])), 0.0, heightM, Limb.Lower, b.HpArcmin, b.SdArcmin)).Ho;
                    string n = "at " + tv[0] + " (" + tv[1] + ")";
                    foreach (string[] v in All(r, gKeys[i])) Add(res, id, "GHA", "Sun", b.Gha, SrFixtures.Angle(v[0]), v[0], "arcmin", n, tv[0]);
                    foreach (string[] v in All(r, hoKeys[i])) Add(res, id, "Ho", "Sun", ho, AltCorr.DegMin(v[0]), v[0], "arcmin", n);
                    if (j++ == 0) sights[i] = new Sight(ut, b.Gha, b.Dec, ho); // the fix uses the first printed time (the text's)
                }
            }
            double drLat = SrFixtures.Angle(First(r, "dr_lat")), drLon = SrFixtures.Angle(First(r, "dr_lon"));
            FixResult f = PositionFix.LeastSquares(sights, 2, drLat, drLon, AltCorr.Num(First(r, "course")), AltCorr.Num(First(r, "speed")), fixUt);
            string note = "our running fix at 1524 UT (1224 ZT) from the text times";
            string lat = First(r, "fix_lat"), lon = First(r, "fix_lon");
            // Evidence for the source: distance of the printed fix from each printed GP against the printed radius.
            double fLat = SrFixtures.Angle(lat), fLon = SrFixtures.Angle(lon);
            foreach (string sfx in new[] { "", "_2" })
            {
                double gpLat = SrFixtures.Angle(First(r, "gp_lat" + sfx)), gpLon = SrFixtures.Angle(First(r, "gp_lon" + sfx));
                double dist = 60.0 * Angles.Acosd(Vec3d.Dot(EqualAltitudeCircle.ToVector(fLat, fLon), EqualAltitudeCircle.ToVector(gpLat, gpLon)));
                Console.WriteLine("  evidence 2011: printed fix to printed GP" + (sfx.Length == 0 ? "1" : "2") + " " + F(dist, "F1")
                    + " nm, printed radius " + First(r, "radius" + sfx) + " nm; our fix to it "
                    + F(60.0 * Angles.Acosd(Vec3d.Dot(EqualAltitudeCircle.ToVector(f.LatDeg, f.LonDeg), EqualAltitudeCircle.ToVector(gpLat, gpLon))), "F1") + " nm");
            }
            Add(res, id, "Fix lat", "Sun", f.LatDeg, SrFixtures.Angle(lat), lat, "arcmin", note);
            AddFixLon(res, id, "Sun", f, lon, note);
            return res;
        }

        [Test]
        public void Bowditch2010FourStarFix() => AssertAll(RunBowditch2010Fix());

        [Test]
        public void Bowditch2011HighAltitudeSunRunningFix() => AssertAll(RunBowditch2011Fix());

        // ================================================================ Nautical Almanac 2019 worked examples

        static Dictionary<string, string> Na(string exampleId)
        {
            var d = new Dictionary<string, string>();
            foreach (string[] row in Tsv.ReadRows(FixturePath.Of("almanac_procedure_examples.tsv")))
                if (row[0] == exampleId) d[row[3]] = row[4];
            return d;
        }

        static double NaUt(string date, string hms)
        {
            ParseDate(date, out int y, out int m, out int d);
            return UtTime.FromCalendar(y, m, d, 0, 0, 0) + SrFixtures.Hours(hms) / 24.0;
        }

        static List<Cmp> RunAlmanacLookups()
        {
            var res = new List<Cmp>();
            var a = Na("s5a_sun_gha_dec");
            double ut = NaUt(a["date_ut"].Substring(0, 10), a["date_ut"].Substring(11));
            BodyAlmanac sun = Almanac.Body(NavBody.Sun, ut);
            Add(res, "NA2019 s5a", "GHA", "Sun", sun.Gha, SrFixtures.Num(a["GHA_deg"]), a["GHA_deg"]);
            Add(res, "NA2019 s5a", "Dec", "Sun", sun.Dec, SrFixtures.Num(a["Dec_deg"]), a["Dec_deg"]);
            var b = Na("s5b_vega_gha_dec");
            double ghaAries = Almanac.GhaAries(ut);
            Almanac.Star(NavStars.IndexOf("Vega"), ut, out double sha, out double dec);
            Add(res, "NA2019 s5b", "GHA Aries", "Aries", ghaAries, Angles.Norm360(SrFixtures.Num(b["GHA_Aries_deg"])), b["GHA_Aries_deg"]);
            Add(res, "NA2019 s5b", "SHA", "Star", sha, SrFixtures.Num(b["SHA_deg"]), b["SHA_deg"]);
            Add(res, "NA2019 s5b", "GHA", "Star", Angles.Norm360(ghaAries + sha), SrFixtures.Num(b["GHA_deg"]), b["GHA_deg"]);
            Add(res, "NA2019 s5b", "Dec", "Star", dec, SrFixtures.Num(b["Dec_deg"]), b["Dec_deg"]);
            return res;
        }

        /// <summary>Example 9 (procedures) and Explanation sec. 15: the same six sights, 2019-08-09, eye 5.4 m, −3 C, 982 mb.</summary>
        static List<Cmp> RunAlmanacReductions()
        {
            var res = new List<Cmp>();
            var ex = Na("s9_reduction");
            var tab = Na("expl15_table_reduction");
            double day = NaUt(ex["date"], "00h 00m 00s");
            double moonUt = day + 10.0 / 24.0, noon = day + 0.5; // Moon at 10h UT (printed); other sights untimed: 12h
            double h = SrFixtures.Num(ex["height_of_eye_m"]), t = SrFixtures.Num(ex["temperature_C"]), p = SrFixtures.Num(ex["pressure_mb"]);
            BodyAlmanac sun = Almanac.Body(NavBody.Sun, noon), moon = Almanac.Body(NavBody.Moon, moonUt), venus = Almanac.Body(NavBody.Venus, noon);
            foreach (string k in new[] { "sun_lower", "sun_upper", "moon_lower", "moon_upper", "venus", "polaris" })
            {
                SextantSight Make(double hs)
                {
                    switch (k)
                    {
                        case "sun_lower": return new SextantSight(hs, 0, h, Limb.Lower, sun.HpArcmin, sun.SdArcmin, t, p);
                        case "sun_upper": return new SextantSight(hs, 0, h, Limb.Upper, sun.HpArcmin, sun.SdArcmin, t, p);
                        case "moon_lower": return SextantSight.Moon(hs, 0, h, Limb.Lower, moon.HpArcmin, 0.0, 0.0, t, p);
                        case "moon_upper": return SextantSight.Moon(hs, 0, h, Limb.Upper, moon.HpArcmin, 0.0, 0.0, t, p);
                        case "venus": return SextantSight.Planet(hs, 0, h, venus.HpArcmin, t, p);
                        default: return SextantSight.Star(hs, 0, h, t, p);
                    }
                }
                string bt = k.StartsWith("sun") ? "Sun" : k.StartsWith("moon") ? "Moon" : k == "venus" ? "Venus" : "Star";
                string note = "OB = 0 as printed; Moon HP ours at 10h UT " + F(moon.HpArcmin, "F2") + "' (printed 56.8')";
                double ho = Corrections.Reduce(Make(SrFixtures.Num(ex[k + ".Hs"]))).Ho;
                Add(res, "NA2019 s9 " + k, "Ho", bt, ho, SrFixtures.Num(ex[k + ".Ho"]), ex[k + ".Ho"], "arcmin", note);
                double ho2 = Corrections.Reduce(Make(AltCorr.DegMin(tab[k + ".Hs"]))).Ho;
                Add(res, "NA2019 expl15 " + k, "Ho", bt, ho2, AltCorr.DegMin(tab[k + ".corrected_altitude"]), tab[k + ".corrected_altitude"], "arcmin", note);
            }
            return res;
        }

        static readonly string[] S12Bodies = { "regulus", "antares", "kochab" };

        /// <summary>Example 12: three-star running fix, 2019-07-04, 20 kn on 325, fix at 21h UT from 32N 15W.</summary>
        static List<Cmp> RunAlmanacFix()
        {
            var res = new List<Cmp>();
            var ex = Na("s12_fix");
            string date = ex["date"];
            var sights = new Sight[3];
            for (int i = 0; i < 3; i++)
            {
                string b = "iter1." + S12Bodies[i] + ".";
                string id = "NA2019 s12 " + S12Bodies[i];
                double ut = NaUt(date, ex[b + "time_ut"]);
                int star = int.Parse(ex[b + "star_no"]);
                Almanac.Star(star, ut, out double sha, out double dec);
                double ga = Almanac.GhaAries(ut), gha = Angles.Norm360(ga + sha);
                Add(res, id, "GHA Aries", "Aries", ga, SrFixtures.Num(ex[b + "GHA_Aries"]), ex[b + "GHA_Aries"]);
                Add(res, id, "SHA", "Star", sha, SrFixtures.Num(ex[b + "SHA"]), ex[b + "SHA"]);
                Add(res, id, "GHA", "Star", gha, SrFixtures.Num(ex[b + "GHA"]), ex[b + "GHA"]);
                Add(res, id, "Dec", "Star", dec, SrFixtures.Num(ex[b + "Dec"]), ex[b + "Dec"]);
                // Hc/Z at the printed dead-reckoned positions of both iterations.
                foreach (string it in new[] { "iter1.", "iter2." })
                {
                    string k = it + S12Bodies[i] + ".";
                    var o = Observer.Standard(SrFixtures.Num(ex[k + "Lat"]), SrFixtures.Num(ex[k + "Long"]), 0.0);
                    Horizontal hz = Sky.Star(star, ut, o);
                    Add(res, id, "Hc", "Star", hz.Hc, SrFixtures.Num(ex[k + "Hc"]), ex[k + "Hc"], "arcmin", it.TrimEnd('.'));
                    Add(res, id, "Zn", "Star", hz.Zn, SrFixtures.Num(ex[k + "Z"]), ex[k + "Z"], "deg", it.TrimEnd('.'));
                }
                sights[i] = new Sight(ut, gha, dec, SrFixtures.Num(ex[b + "Ho"]));
            }
            double fixUt = NaUt(date, ex["time_of_fix_ut"]);
            FixResult f = PositionFix.LeastSquares(sights, 3, SrFixtures.Num(ex["BF_iter1_deg"]), SrFixtures.Num(ex["LF_iter1_deg"]),
                SrFixtures.Num(ex["course_deg"]), SrFixtures.Num(ex["speed_kn"]), fixUt);
            Add(res, "NA2019 s12", "Fix lat", "Star", f.LatDeg, SrFixtures.Num(ex["iter2.BI"]), ex["iter2.BI"], "arcmin", "iterated to 0.001 nm");
            AddFixLon(res, "NA2019 s12", "Star", f, ex["iter2.LI"], "iterated to 0.001 nm");
            return res;
        }

        [Test]
        public void AlmanacGhaDecLookups() => AssertAll(RunAlmanacLookups());

        [Test]
        public void AlmanacSixSightReduction() => AssertAll(RunAlmanacReductions());

        [Test]
        public void AlmanacThreeStarRunningFix() => AssertAll(RunAlmanacFix());

        // ================================================================ summary

        [Test]
        public void PipelineSummary()
        {
            var all = new List<Cmp>();
            var b = Bowditch();
            var ids = new List<string>(b.Keys);
            ids.Sort(StringComparer.Ordinal);
            var skipped = new List<string>();
            int run = 0;
            foreach (string id in ids)
            {
                string why = SkipReason(id, b[id]);
                if (why != null) { skipped.Add(id + ": " + why); continue; }
                all.AddRange(RunBowditch(id));
                run++;
            }
            all.AddRange(RunBowditch2010Fix());
            all.AddRange(RunBowditch2011Fix());
            all.AddRange(RunAlmanacLookups());
            all.AddRange(RunAlmanacReductions());
            all.AddRange(RunAlmanacFix());

            Console.WriteLine("Full pipelines (our ephemeris, no almanac lookups) vs printed values. " + run + " Bowditch examples run, "
                + skipped.Count + " skipped; Nautical Almanac 2019 examples 5, 9, 12 and Explanation 15.");
            Console.WriteLine("Worst |ours - printed| per quantity and body type (known-inconsistent printed values excluded):");
            var keys = new List<string>();
            var worst = new Dictionary<string, Cmp>();
            var count = new Dictionary<string, int>();
            foreach (Cmp c in all)
            {
                if (c.Known != null) continue;
                string k = c.Qty.PadRight(10) + " " + c.BodyType.PadRight(7);
                if (!worst.ContainsKey(k)) { keys.Add(k); worst[k] = c; count[k] = 0; }
                count[k]++;
                if (c.Err > worst[k].Err) worst[k] = c;
            }
            keys.Sort(StringComparer.Ordinal);
            foreach (string k in keys)
                Console.WriteLine("  " + k + " n=" + count[k].ToString().PadLeft(3) + "  worst " + F(worst[k].Err) + " " + worst[k].Unit
                    + "  at " + worst[k].Id + " (" + worst[k].Detail + ")");
            Console.WriteLine("Known-inconsistent printed values (measured, not asserted):");
            foreach (Cmp c in all) if (c.Known != null) Console.WriteLine("  " + c);
            Console.WriteLine("Skipped examples:");
            foreach (string s in skipped) Console.WriteLine("  " + s);

            foreach (Cmp c in all) if (c.Known == null) Assert.That(c.Err, Is.LessThanOrEqualTo(c.Tol), c.ToString());
        }
    }
}
