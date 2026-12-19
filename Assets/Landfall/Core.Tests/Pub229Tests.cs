using System;
using System.Collections.Generic;
using System.Globalization;
using NUnit.Framework;

namespace Landfall.Core.Tests
{
    /// <summary>Rigorous Hc and Z against NGA Pub. 229 table entries and the worked examples of its introductions.</summary>
    public class Pub229Tests
    {
        // Pub. 229 E.1 (reference/raw/pub229/intro_vol1.txt): tabular values are rounded to 0.1' and 0.1 deg
        // (max error 0.05' / 0.05 deg). The contract tolerance for table values is 0.1'.
        const double TableHcArcmin = 0.1;
        const double TableZDeg = 0.1;
        // d is the difference of two tabular altitudes, each rounded to 0.1': at most 2 x 0.05' = 0.1' from the exact difference.
        const double TableDArcmin = 0.1;
        // E.1: max error of an interpolated altitude 0.19' (second differences negligible), 0.31' (second-difference
        // correction included); azimuth angle interpolated linearly to about 0.2 deg.
        const double LinearHcArcmin = 0.19;
        const double DsdHcArcmin = 0.31;
        const double InterpZDeg = 0.2;

        /// <summary>Pub. 229 azimuth angle Z from Zn by the rules printed on each opening (inverted).</summary>
        static double ZFromZn(double zn, bool northLat, double lha)
        {
            double z;
            if (northLat) z = lha > 180.0 ? zn : 360.0 - zn;
            else z = lha > 180.0 ? 180.0 - zn : zn - 180.0;
            return Angles.Norm360(z);
        }

        /// <summary>Zn from the tabulated Z by the printed rule.</summary>
        static double ZnFromZ(double z, bool northLat, double lha)
        {
            if (northLat) return Angles.Norm360(lha > 180.0 ? z : 360.0 - z);
            return Angles.Norm360(lha > 180.0 ? 180.0 - z : 180.0 + z);
        }

        static List<string[]> TableRows() => Tsv.ReadRows(FixturePath.Of("pub229_table.tsv"));

        [Test]
        public void TableEntries()
        {
            double worstHc = 0, worstZ = 0, worstD = 0;
            int over005 = 0, n = 0, zenithSkipped = 0, zOver005 = 0;
            string worstHcAt = "", worstDAt = "";
            foreach (string[] r in TableRows())
            {
                double lat = SrFixtures.Num(r[2]), lha = SrFixtures.Num(r[3]), decAbs = SrFixtures.Num(r[4]);
                double s = r[5] == "SAME" ? 1.0 : -1.0;
                double hcPrinted = SrFixtures.Num(r[6]) + SrFixtures.Num(r[7]) / 60.0;
                string where = "vol " + r[0] + " p" + r[1] + " lat " + r[2] + " lha " + r[3] + " dec " + r[4] + " " + r[5];

                // Tables are entered with latitude taken north; contrary name = southern declination.
                SightReduction.HcZn(lat, s * decAbs, lha, out double hc, out double zn);
                double eHc = Math.Abs(hc - hcPrinted) * 60.0;
                if (eHc > 0.05) over005++;
                if (eHc > worstHc) { worstHc = eHc; worstHcAt = where; }
                Assert.That(eHc, Is.LessThanOrEqualTo(TableHcArcmin), where + " Hc");

                SightReduction.HcZn(lat, s * (decAbs + 1.0), lha, out double hcNext, out _);
                double eD = Math.Abs((hcNext - hc) * 60.0 - SrFixtures.Num(r[8]));
                if (eD > worstD) { worstD = eD; worstDAt = where; }
                Assert.That(eD, Is.LessThanOrEqualTo(TableDArcmin + 1e-9), where + " d");

                if (90.0 - hc < 1e-9)
                {
                    zenithSkipped++; // Z indeterminate; Pub. 229 tabulates 90 or half the preceding value (E.1)
                }
                else
                {
                    double eZ = Math.Abs(SrFixtures.AngDiff(ZFromZn(zn, true, lha), SrFixtures.Num(r[9])));
                    worstZ = Math.Max(worstZ, eZ);
                    if (eZ > 0.05) zOver005++;
                    Assert.That(eZ, Is.LessThanOrEqualTo(TableZDeg), where + " Z");
                }

                n++;
            }

            Console.WriteLine("Pub. 229 table: " + n + " entries. Hc worst " + SrFixtures.F(worstHc, 4) + "' (" + worstHcAt + "), "
                + over005 + " above 0.05'. Z worst " + SrFixtures.F(worstZ, 4) + " deg, " + zOver005 + " above 0.05 deg ("
                + zenithSkipped + " zenith entries without Z). d worst " + SrFixtures.F(worstD, 4) + "' (" + worstDAt + ")");
            Assert.That(n, Is.EqualTo(374));
        }

        [Test]
        public void ZToZnRulesBothHemispheres()
        {
            double worst = 0;
            int n = 0;
            foreach (string[] r in TableRows())
            {
                double lat = SrFixtures.Num(r[2]), lha = SrFixtures.Num(r[3]), decAbs = SrFixtures.Num(r[4]);
                double s = r[5] == "SAME" ? 1.0 : -1.0;
                double z = SrFixtures.Num(r[9]);
                SightReduction.HcZn(lat, s * decAbs, lha, out double hc, out _);
                if (90.0 - hc < 1e-9) continue;

                // Each entry serves LHA x and 360 - x, north and south latitude (declination name kept).
                foreach (double l in new[] { lha, 360.0 - lha })
                {
                    if (l >= 360.0 || (l != lha && (lha == 0.0 || lha == 180.0))) continue;
                    foreach (bool north in new[] { true, false })
                    {
                        double h = north ? 1.0 : -1.0;
                        SightReduction.HcZn(h * lat, h * s * decAbs, l, out _, out double zn);
                        double e = Math.Abs(SrFixtures.AngDiff(zn, ZnFromZ(z, north, l)));
                        worst = Math.Max(worst, e);
                        Assert.That(e, Is.LessThanOrEqualTo(TableZDeg),
                            "vol " + r[0] + " p" + r[1] + " lat " + (north ? "N" : "S") + r[2] + " LHA " + l + " dec " + r[4] + " " + r[5]);
                        n++;
                    }
                }
            }

            Console.WriteLine("Pub. 229 Z -> Zn rules: " + n + " hemisphere/LHA cases, worst " + SrFixtures.F(worst, 4) + " deg");
        }

        // ---------------- Worked examples ----------------

        sealed class Example
        {
            public string Vol, Section, Id, Kind, Lat, Name, Lha, Dec, TabHc, Dsd, DsdCorr, TabZ, Hc, Z, Zn, Ho, Intercept;
            public Dictionary<string, string> Extra = new Dictionary<string, string>();
            public string Label => "vol " + Vol + " " + Section + " " + Id;
        }

        static List<Example> Examples()
        {
            var list = new List<Example>();
            foreach (string[] r in Tsv.ReadRows(FixturePath.Of("pub229_examples.tsv")))
            {
                var e = new Example
                {
                    Vol = r[0], Section = r[2], Id = r[3], Kind = r[4], Lat = r[5], Name = r[6], Lha = r[7], Dec = r[8],
                    TabHc = r[9], Dsd = r[11], DsdCorr = r[12], TabZ = r[13], Hc = r[14], Z = r[15], Zn = r[16],
                    Ho = r[17], Intercept = r[18],
                };
                foreach (string kv in r[19].Split(';'))
                {
                    int eq = kv.IndexOf('=');
                    if (eq > 0 && !e.Extra.ContainsKey(kv.Substring(0, eq))) e.Extra[kv.Substring(0, eq)] = kv.Substring(eq + 1);
                }

                list.Add(e);
            }

            return list;
        }

        /// <summary>Latitude and declination signs: hemisphere letters, with the declination's sign set by the printed name when given.</summary>
        static void LatDec(Example e, out double lat, out double dec)
        {
            lat = SrFixtures.Angle(e.Lat);
            dec = SrFixtures.Angle(e.Dec);
            if (e.Name == "SAME" || e.Name == "CONTRARY")
                dec = Math.Abs(dec) * ((e.Name == "SAME") == (lat >= 0) ? 1 : -1);
        }

        static bool IsErratum(Example e) =>
            (e.Vol == "3" && e.Id == "zenith-i");

        static readonly HashSet<string> NotSightReduction = new HashSet<string>
        {
            "star_id", "gc_points", "lat_lha_graphical", "composite_sailing",
        };

        [Test]
        public void WorkedExamples()
        {
            var worst = new Dictionary<string, double[]>(); // kind -> {Hc', Zn deg, intercept nm}
            int checkedHc = 0, checkedZ = 0, skipped = 0;
            foreach (Example e in Examples())
            {
                if (NotSightReduction.Contains(e.Kind) || IsErratum(e)) { skipped++; continue; }
                LatDec(e, out double lat, out double dec);
                double lha = SrFixtures.Angle(e.Lha);
                bool dsd = e.DsdCorr.Length > 0;
                double hcTol = dsd ? DsdHcArcmin : LinearHcArcmin, zTol = InterpZDeg;
                if (!worst.ContainsKey(e.Kind)) worst[e.Kind] = new double[3];
                double[] w = worst[e.Kind];

                if (e.Kind == "table_lookup")
                {
                    SightReduction.HcZn(lat, dec, lha, out double hc, out double zn);
                    double hcExp = e.Extra.ContainsKey("actual_alt") ? SrFixtures.Angle(e.Extra["actual_alt"]) : SrFixtures.Angle(e.TabHc);
                    double zExp = e.Extra.ContainsKey("actual_z") ? SrFixtures.Num(e.Extra["actual_z"]) : SrFixtures.Num(e.TabZ);
                    Track(w, 0, Math.Abs(hc - hcExp) * 60.0, TableHcArcmin, e.Label + " Hc");
                    Track(w, 1, Math.Abs(SrFixtures.AngDiff(ZFromZn(zn, lat >= 0, lha), zExp)), TableZDeg, e.Label + " Z");
                    checkedHc++; checkedZ++;
                    foreach (var kv in e.Extra)
                    {
                        if (!kv.Key.StartsWith("alt_at_dec")) continue;
                        double d2 = SrFixtures.Num(kv.Key.Substring("alt_at_dec".Length)) * Math.Sign(dec);
                        SightReduction.HcZn(lat, d2, lha, out double h2, out double zn2);
                        Track(w, 0, Math.Abs(h2 - SrFixtures.Angle(kv.Value)) * 60.0, TableHcArcmin, e.Label + " " + kv.Key);
                        checkedHc++;
                        string zKey = e.Extra.ContainsKey("actual_z_at_dec" + kv.Key.Substring(10)) ? "actual_z_at_dec" : "z_at_dec";
                        if (e.Extra.TryGetValue(zKey + kv.Key.Substring(10), out string zs))
                        {
                            Track(w, 1, Math.Abs(SrFixtures.AngDiff(ZFromZn(zn2, lat >= 0, lha), SrFixtures.Num(zs))), TableZDeg, e.Label + " " + zKey);
                            checkedZ++;
                        }
                    }

                    continue;
                }

                if (e.Kind == "zenith")
                {
                    // Entered at the whole-degree LHA of the assumed longitude; the result is plotted from
                    // the tabular latitude augmented by the declination increment (C.5).
                    double plot = Math.Abs(SrFixtures.Angle(e.Extra["plot_from_lat"]));
                    lat = plot * (lat >= 0 ? 1 : -1);
                    lha = Angles.Norm360(Math.Round(lha));
                    hcTol = DsdHcArcmin; // E.1 gives no bound inside 4 deg of the zenith; the second-difference bound is used
                }

                if (e.Kind == "lat_lha_diagram")
                {
                    // Hc at the DR by direct computation (hc_direct); the diagram result is graphical and is only reported.
                    SightReduction.HcZn(lat, dec, lha, out double hcDr, out _);
                    Track(w, 0, Math.Abs(hcDr - SrFixtures.Angle(e.Extra["hc_direct"])) * 60.0, 0.1, e.Label + " hc_direct");
                    double graphical = Math.Abs(hcDr - SrFixtures.Angle(e.Hc)) * 60.0;
                    Console.WriteLine(e.Label + ": graphical diagram Hc differs from rigorous by " + SrFixtures.F(graphical, 2) + "' (reported only)");
                    // The AP is the whole-degree latitude and LHA next to the DR whose tabular Hc (whole Dec) is the
                    // printed tab_hc. Vol 6 prints the Zn of the AP (Z interpolated for Dec only); vol 5 prints the AP
                    // value as zn_interp_dec and, as zn, the value interpolated for LHA, Lat and Dec (i.e. at the DR).
                    double decWhole = Math.Sign(dec) * Math.Floor(Math.Abs(dec));
                    double tabHc = SrFixtures.Angle(e.TabHc), best = double.MaxValue, apLat = 0, apLha = 0;
                    foreach (double la in new[] { Math.Floor(Math.Abs(lat)), Math.Ceiling(Math.Abs(lat)) })
                    foreach (double lh in new[] { Math.Floor(lha), Math.Ceiling(lha) })
                    {
                        SightReduction.HcZn(la * Math.Sign(lat), decWhole, lh, out double h, out _);
                        if (Math.Abs(h - tabHc) < best) { best = Math.Abs(h - tabHc); apLat = la * Math.Sign(lat); apLha = lh; }
                    }

                    Track(w, 0, best * 60.0, TableHcArcmin, e.Label + " tab_hc at the AP");
                    SightReduction.HcZn(apLat, dec, apLha, out _, out double znAp);
                    SightReduction.HcZn(lat, dec, lha, out _, out double znDr);
                    if (e.Extra.ContainsKey("zn_interp_dec"))
                    {
                        Track(w, 1, Math.Abs(SrFixtures.AngDiff(znAp, SrFixtures.Num(e.Extra["zn_interp_dec"]))), zTol, e.Label + " Zn at AP");
                        Track(w, 1, Math.Abs(SrFixtures.AngDiff(znDr, SrFixtures.Num(e.Zn))), zTol, e.Label + " Zn at DR");
                        checkedZ++;
                    }
                    else
                    {
                        Track(w, 1, Math.Abs(SrFixtures.AngDiff(znAp, SrFixtures.Num(e.Zn))), zTol, e.Label + " Zn at AP");
                    }

                    checkedHc += 2; checkedZ++;
                    continue;
                }

                SightReduction.HcZn(lat, dec, lha, out double hcR, out double znR);
                if (e.Hc.Length > 0)
                {
                    Track(w, 0, Math.Abs(hcR - SrFixtures.Angle(e.Hc)) * 60.0, hcTol, e.Label + " Hc");
                    checkedHc++;
                }

                // Great-circle rows print courses and Z conversions of the sailing problem, not the sight's Zn.
                if (e.Zn.Length > 0 && e.Kind != "great_circle")
                {
                    Track(w, 1, Math.Abs(SrFixtures.AngDiff(znR, SrFixtures.Num(e.Zn))), zTol, e.Label + " Zn");
                    checkedZ++;
                }

                if (e.Ho.Length > 0 && e.Intercept.Length > 0)
                {
                    double p = SrFixtures.Num(e.Intercept.Substring(0, e.Intercept.Length - 1));
                    if (e.Intercept.EndsWith("A")) p = -p;
                    double hoDeg = SrFixtures.Angle(e.Ho);
                    Assert.That(SightReduction.InterceptNm(hoDeg, SrFixtures.Angle(e.Hc)), Is.EqualTo(p).Within(1e-9), e.Label + " printed intercept");
                    Track(w, 2, Math.Abs(SightReduction.InterceptNm(hoDeg, hcR) - p), hcTol, e.Label + " intercept");
                }
            }

            foreach (var kv in worst)
                Console.WriteLine("Pub. 229 examples, " + kv.Key + ": worst Hc " + SrFixtures.F(kv.Value[0], 3) + "', Zn/Z "
                    + SrFixtures.F(kv.Value[1], 3) + " deg, intercept " + SrFixtures.F(kv.Value[2], 3) + " nm");
            Console.WriteLine("Pub. 229 examples: " + checkedHc + " altitudes and " + checkedZ + " azimuths checked; "
                + skipped + " rows not sight reductions (star id, great-circle points, graphical, composite sailing) or errata");
        }

        static void Track(double[] w, int i, double err, double tol, string label)
        {
            w[i] = Math.Max(w[i], err);
            Assert.That(err, Is.LessThanOrEqualTo(tol + 1e-9), label);
        }

        [Test]
        public void KnownErratumVol6ZenithIiTabularAltitude()
        {
            // Vol 6 C.4 zenith example ii prints Hc 88 47.2' for Lat 80 Dec 78 (LHA 355, same name); with the
            // printed difference +2.3' from 87 44.9' it must be 87 47.2', which is what the table page prints
            // (fixture note). The rigorous value confirms the table: the intro's figure is 60' high.
            Example e = Examples().Find(x => x.Vol == "6" && x.Id == "zenith-ii");
            double printed = SrFixtures.Angle(e.Extra["tab_hc_lat80_dec78"]);
            double base79 = SrFixtures.Angle(e.Extra["tab_hc_lat79_dec77"]);
            string[] diffs = e.Extra["hc_diffs"].Split(',');
            SightReduction.HcZn(80.0, 78.0, 355.0, out double hc, out _);
            Assert.That((printed - hc) * 60.0, Is.EqualTo(60.0).Within(TableHcArcmin));
            Assert.That(Math.Abs(base79 + SrFixtures.Num(diffs[1]) / 60.0 - hc) * 60.0, Is.LessThanOrEqualTo(TableHcArcmin));
        }

        [Test]
        public void KnownErratumVol3ZenithIHemispheres()
        {
            // Vol 3 C.5 zenith example i prints Lat 31 06'S with Dec 28 35.1'N but "Plot from Lat. 31 35.1'N".
            // Taken as printed (contrary name) the body would be ~30 deg from the zenith; read as same name (north),
            // the printed Hc and Zn are reproduced. Kept as a documented source inconsistency.
            Example e = Examples().Find(x => x.Vol == "3" && x.Id == "zenith-i");
            double dec = SrFixtures.Angle(e.Dec);
            double plot = Math.Abs(SrFixtures.Angle(e.Extra["plot_from_lat"]));
            double lha = Math.Round(SrFixtures.Angle(e.Lha));
            double hcPrinted = SrFixtures.Angle(e.Hc);

            SightReduction.HcZn(-plot, dec, lha, out double hcAsPrinted, out _);
            Assert.That(Math.Abs(hcAsPrinted - hcPrinted), Is.GreaterThan(30.0));

            SightReduction.HcZn(plot, dec, lha, out double hcSame, out double znSame);
            Assert.That(Math.Abs(hcSame - hcPrinted) * 60.0, Is.LessThanOrEqualTo(DsdHcArcmin));
            Assert.That(Math.Abs(SrFixtures.AngDiff(znSame, SrFixtures.Num(e.Zn))), Is.LessThanOrEqualTo(InterpZDeg));
            Console.WriteLine("vol 3 zenith-i: as printed (S/N) Hc off by " + SrFixtures.F((hcAsPrinted - hcPrinted), 2)
                + " deg; read N/N off by " + SrFixtures.F((hcSame - hcPrinted) * 60, 3) + "'");
        }
    }
}
