using System;
using System.Collections.Generic;
using System.Globalization;
using NUnit.Framework;

namespace Landfall.Core.Tests
{
    /// <summary>Almanac.Body against JPL Horizons (geocentric apparent of date) and the USNO celestial navigation service.</summary>
    public class AlmanacBodyTests
    {
        const double ToleranceArcmin = 1.0;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // ---------------------------------------------------------------- fixtures

        sealed class HorizonsRow
        {
            public string Utc;
            public NavBody Body;
            public double JdUt, RaDeg, DecDeg, GastHours, Dut1S, VMag, AngDiamArcsec, RangeAu, TdbMinusUtS;

            /// <summary>UT1 days since J2000.0: Horizons' UTC tag plus UT1−UTC.</summary>
            public double Ut1 => JdUt - UtTime.J2000JulianDate + Dut1S / 86400.0;

            /// <summary>TT (≈ TDB) days since J2000.0 of the same instant, on Horizons' time scale.</summary>
            public double Tt => JdUt - UtTime.J2000JulianDate + TdbMinusUtS / 86400.0;

            public double GhaDeg => Angles.Norm360(GastHours * 15.0 - RaDeg);

            public override string ToString() => Utc + " " + Body;
        }

        sealed class UsnoRow
        {
            public string Utc;
            public NavBody Body;
            public double Ut1, GhaDeg, DecDeg, HcDeg, SdDeg, GhaAriesDeg;

            public override string ToString() => Utc + " " + Body;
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

        static double Num(string s) => s == "n.a." || s.Length == 0 ? double.NaN : double.Parse(s, Inv);

        static List<HorizonsRow> horizons;

        static List<HorizonsRow> Horizons()
        {
            if (horizons != null) return horizons;
            var list = new List<HorizonsRow>();
            foreach (string[] r in Tsv.ReadRows(FixturePath.Of("horizons_geocentric.tsv")))
            {
                if (r[0] == "utc_iso") continue;
                if (!TryBody(r[2], out NavBody body)) throw new FormatException("unknown body " + r[2]);
                list.Add(new HorizonsRow
                {
                    Utc = r[0], Body = body, JdUt = Num(r[1]), RaDeg = Num(r[3]), DecDeg = Num(r[4]),
                    GastHours = Num(r[5]), Dut1S = Num(r[6]), VMag = Num(r[7]), AngDiamArcsec = Num(r[8]),
                    RangeAu = Num(r[9]), TdbMinusUtS = Num(r[11]),
                });
            }
            return horizons = list;
        }

        static List<UsnoRow> usno;

        static List<UsnoRow> Usno()
        {
            if (usno != null) return usno;
            var list = new List<UsnoRow>();
            foreach (string[] r in Tsv.ReadRows(FixturePath.Of("usno_celnav.tsv")))
            {
                if (r[0] == "utc_iso") continue;
                if (!TryBody(r[3], out NavBody body)) continue;
                string iso = r[0]; // yyyy-MM-ddTHH:mm:ss, UT1
                double ut1 = UtTime.FromCalendar(
                    int.Parse(iso.Substring(0, 4), Inv), int.Parse(iso.Substring(5, 2), Inv), int.Parse(iso.Substring(8, 2), Inv),
                    int.Parse(iso.Substring(11, 2), Inv), int.Parse(iso.Substring(14, 2), Inv), double.Parse(iso.Substring(17, 2), Inv));
                list.Add(new UsnoRow
                {
                    Utc = iso, Body = body, Ut1 = ut1, GhaDeg = Num(r[5]), DecDeg = Num(r[6]), HcDeg = Num(r[7]),
                    SdDeg = Num(r[11]), GhaAriesDeg = Num(r[14]),
                });
            }
            return usno = list;
        }

        static IEnumerable<object> HorizonsCases()
        {
            foreach (HorizonsRow r in Horizons()) yield return r;
        }

        static IEnumerable<object> UsnoCases()
        {
            foreach (UsnoRow r in Usno()) yield return r;
        }

        // ---------------------------------------------------------------- helpers

        static double DiffArcsec(double a, double b) => Math.Abs(Angles.Norm180(a - b)) * 3600.0;

        /// <summary>Great-circle separation of two (RA, Dec) points, arcseconds.</summary>
        static double SeparationArcsec(double ra1, double dec1, double ra2, double dec2)
        {
            double sd = Angles.Sind((dec2 - dec1) / 2.0), sr = Angles.Sind((ra2 - ra1) / 2.0);
            double h = sd * sd + Angles.Cosd(dec1) * Angles.Cosd(dec2) * sr * sr;
            return 2.0 * Angles.Asind(Math.Sqrt(h)) * 3600.0;
        }

        /// <summary>UT whose engine TT equals `tt` (for the same-TT comparison only).</summary>
        static double UtAtTt(double tt) => CosineKitty.AstroTime.FromTerrestrialTime(tt).ut;

        static string F(double x, string fmt = "F2") => x.ToString(fmt, Inv);

        sealed class Worst
        {
            public double Value = 0.0;
            public string At = "";
            public void Add(double v, string at) { if (v >= Value) { Value = v; At = at; } }
            public override string ToString() => F(Value) + " (" + At + ")";
        }

        // ---------------------------------------------------------------- Horizons: GHA and Dec

        [TestCaseSource(nameof(HorizonsCases))]
        public void GhaDecMatchHorizonsAtSameUt1(object row)
        {
            var r = (HorizonsRow)row;
            BodyAlmanac b = Almanac.Body(r.Body, r.Ut1);
            double ghaErr = DiffArcsec(b.Gha, r.GhaDeg) / 60.0, decErr = Math.Abs(b.Dec - r.DecDeg) * 60.0;
            Assert.That(ghaErr, Is.LessThanOrEqualTo(ToleranceArcmin), "GHA error, arcmin");
            Assert.That(decErr, Is.LessThanOrEqualTo(ToleranceArcmin), "Dec error, arcmin");
        }

        [Test]
        public void HorizonsPositionSummary()
        {
            var bodies = (NavBody[])Enum.GetValues(typeof(NavBody));
            Console.WriteLine("Almanac.Body vs JPL Horizons, worst case in arcsec over all instants (1990-2050).");
            Console.WriteLine("  same UT1: library evaluated at UT1 = UTC + dut1_s (engine delta-T).");
            Console.WriteLine("  same TT : library evaluated at Horizons' TT (position); GHA = GHA Aries(UT1) + SHA.");
            Console.WriteLine("  -2025 / 2026+ split: instants before / after 2026-01-01 (Horizons' frozen future delta-T).");
            double worstAll = 0.0;
            foreach (NavBody body in bodies)
            {
                Worst sepU = new Worst(), ghaU = new Worst(), decU = new Worst();
                Worst sepT = new Worst(), ghaT = new Worst(), decT = new Worst();
                Worst ghaUPast = new Worst(), sepUPast = new Worst();
                foreach (HorizonsRow r in Horizons())
                {
                    if (r.Body != body) continue;
                    string at = r.Utc.Substring(0, 10);
                    bool past = string.CompareOrdinal(r.Utc, "2026") < 0;

                    BodyAlmanac u = Almanac.Body(body, r.Ut1);
                    double sep = SeparationArcsec(360.0 - u.Sha, u.Dec, r.RaDeg, r.DecDeg);
                    double gha = DiffArcsec(u.Gha, r.GhaDeg);
                    sepU.Add(sep, at); ghaU.Add(gha, at); decU.Add(Math.Abs(u.Dec - r.DecDeg) * 3600.0, at);
                    if (past) { sepUPast.Add(sep, at); ghaUPast.Add(gha, at); }
                    worstAll = Math.Max(worstAll, Math.Max(gha, Math.Abs(u.Dec - r.DecDeg) * 3600.0));

                    BodyAlmanac t = Almanac.Body(body, UtAtTt(r.Tt));
                    sepT.Add(SeparationArcsec(360.0 - t.Sha, t.Dec, r.RaDeg, r.DecDeg), at);
                    ghaT.Add(DiffArcsec(Almanac.GhaAries(r.Ut1) + t.Sha, r.GhaDeg), at);
                    decT.Add(Math.Abs(t.Dec - r.DecDeg) * 3600.0, at);
                }
                Console.WriteLine(body.ToString().PadRight(8)
                    + " sameUT1: sep " + sepU + " GHA " + ghaU + " Dec " + decU
                    + " | -2025: sep " + sepUPast + " GHA " + ghaUPast
                    + " | sameTT: sep " + sepT + " GHA " + ghaT + " Dec " + decT);
            }

            Worst gast = new Worst();
            foreach (HorizonsRow r in Horizons())
                if (r.Body == NavBody.Sun) gast.Add(DiffArcsec(Almanac.GhaAries(r.Ut1), r.GastHours * 15.0), r.Utc.Substring(0, 10));
            Console.WriteLine("GHA Aries vs Horizons GAST at UT1: worst " + gast + " arcsec");
            Assert.That(worstAll / 60.0, Is.LessThanOrEqualTo(ToleranceArcmin));
        }

        // ---------------------------------------------------------------- Horizons: SD, HP, distance, magnitude

        [Test]
        public void HorizonsPhysicalSummary()
        {
            var bodies = (NavBody[])Enum.GetValues(typeof(NavBody));
            Console.WriteLine("Almanac.Body physical quantities vs JPL Horizons (same TT), worst case:");
            double worstSd = 0.0, worstHp = 0.0, worstPlanetMag = 0.0;
            foreach (NavBody body in bodies)
            {
                Worst sd = new Worst(), hp = new Worst(), dist = new Worst(), mag = new Worst();
                foreach (HorizonsRow r in Horizons())
                {
                    if (r.Body != body) continue;
                    string at = r.Utc.Substring(0, 10);
                    BodyAlmanac t = Almanac.Body(body, UtAtTt(r.Tt));
                    double sdErr = Math.Abs(t.SdArcmin * 60.0 - r.AngDiamArcsec / 2.0);
                    sd.Add(sdErr, at);
                    worstSd = Math.Max(worstSd, sdErr);
                    double hpExpected = Angles.DegToArcmin(Angles.Asind(Almanac.EarthEquatorialRadiusKm / (r.RangeAu * 149597870.700)));
                    double hpErr = Math.Abs(t.HpArcmin - hpExpected) * 60.0;
                    hp.Add(hpErr, at);
                    worstHp = Math.Max(worstHp, hpErr);
                    dist.Add(Math.Abs(t.DistanceAu - r.RangeAu) * 149597870.700, at);
                    if (!double.IsNaN(r.VMag))
                    {
                        double m = Math.Abs(t.Magnitude - r.VMag);
                        mag.Add(m, at);
                        if (body != NavBody.Sun && body != NavBody.Moon) worstPlanetMag = Math.Max(worstPlanetMag, m);
                    }
                }
                Console.WriteLine(body.ToString().PadRight(8) + " SD " + sd + " arcsec, HP " + hp + " arcsec, distance "
                    + dist + " km, magnitude " + mag + " mag");
            }
            // Magnitude is measured, not asserted, against Horizons: the library uses Astronomy Engine's photometric
            // formulas, Horizons its own planet models, and the two differ by up to ~0.2 mag for Mars (near opposition)
            // and Saturn (ring term). Magnitudes are asserted against the printed Almanac in DailyPageTests.
            Console.WriteLine("Worst planet magnitude difference from Horizons (not asserted): " + F(worstPlanetMag) + " mag");
            Assert.That(worstSd / 60.0, Is.LessThanOrEqualTo(0.1), "SD, arcmin");
            Assert.That(worstHp / 60.0, Is.LessThanOrEqualTo(0.1), "HP, arcmin");
        }

        // ---------------------------------------------------------------- USNO

        [TestCaseSource(nameof(UsnoCases))]
        public void GhaDecMatchUsno(object row)
        {
            var r = (UsnoRow)row;
            BodyAlmanac b = Almanac.Body(r.Body, r.Ut1);
            Assert.That(DiffArcsec(b.Gha, r.GhaDeg) / 60.0, Is.LessThanOrEqualTo(ToleranceArcmin), "GHA error, arcmin");
            Assert.That(Math.Abs(b.Dec - r.DecDeg) * 60.0, Is.LessThanOrEqualTo(ToleranceArcmin), "Dec error, arcmin");
        }

        [Test]
        public void UsnoSummary()
        {
            var bodies = (NavBody[])Enum.GetValues(typeof(NavBody));
            Console.WriteLine("Almanac.Body vs USNO celnav (UT1), worst case in arcsec (Venus: USNO is centre of light, ours centre of disk):");
            double worst = 0.0;
            foreach (NavBody body in bodies)
            {
                Worst gha = new Worst(), dec = new Worst(), sep = new Worst();
                int n = 0;
                foreach (UsnoRow r in Usno())
                {
                    if (r.Body != body) continue;
                    string at = r.Utc.Substring(0, 10);
                    BodyAlmanac b = Almanac.Body(body, r.Ut1);
                    double g = DiffArcsec(b.Gha, r.GhaDeg), d = Math.Abs(b.Dec - r.DecDeg) * 3600.0;
                    gha.Add(g, at); dec.Add(d, at);
                    // Separation on the sky, RA taken as GHA Aries − GHA from each source.
                    sep.Add(SeparationArcsec(-b.Gha, b.Dec, -r.GhaDeg, r.DecDeg), at);
                    worst = Math.Max(worst, Math.Max(g, d));
                    n++;
                }
                Console.WriteLine(body.ToString().PadRight(8) + " n=" + n + " GHA " + gha + " Dec " + dec + " sep " + sep);
            }

            Worst sdSun = new Worst(), sdMoon = new Worst();
            foreach (UsnoRow r in Usno())
            {
                if (double.IsNaN(r.SdDeg)) continue;
                BodyAlmanac b = Almanac.Body(r.Body, r.Ut1);
                if (r.Body == NavBody.Sun) sdSun.Add(Math.Abs(b.SdArcmin / 60.0 - r.SdDeg) * 3600.0, r.Utc.Substring(0, 10));
                if (r.Body == NavBody.Moon)
                {
                    // USNO's Moon SD includes augmentation; augment ours for an observer at the fixture's geocentric
                    // altitude Hc on a sphere of radius a (topocentric distance from the cosine rule).
                    double rho = Almanac.EarthEquatorialRadiusKm / Angles.Sind(b.HpArcmin / 60.0);
                    double a = Almanac.EarthEquatorialRadiusKm;
                    double topo = Math.Sqrt(rho * rho + a * a - 2.0 * rho * a * Angles.Sind(r.HcDeg));
                    double sdAug = Angles.Asind(Almanac.MoonRadiusInEarthRadii * a / topo);
                    sdMoon.Add(Math.Abs(sdAug - r.SdDeg) * 3600.0, r.Utc.Substring(0, 10));
                }
            }
            Console.WriteLine("SD vs USNO: Sun " + sdSun + " arcsec; Moon (augmented) " + sdMoon + " arcsec");
            Assert.That(worst / 60.0, Is.LessThanOrEqualTo(ToleranceArcmin));
            Assert.That(sdSun.Value / 60.0, Is.LessThanOrEqualTo(0.1), "Sun SD, arcmin");
        }
    }
}
