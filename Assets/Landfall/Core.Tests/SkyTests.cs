using System;
using System.Collections.Generic;
using System.Globalization;
using NUnit.Framework;

namespace Landfall.Core.Tests
{
    /// <summary>
    /// Sky (observer-level apparent sky): frame algebra, JPL Horizons topocentric places, USNO celnav Hc/Zn and altitude
    /// corrections, the rigorous-geometry vs Almanac-formula residual, and allocations per entry point.
    /// </summary>
    public class SkyTests
    {
        const double ContractArcmin = 1.0; // ephemeris quantities and full pipelines
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        static double Num(string s) => s == "n.a." || s.Length == 0 ? double.NaN : double.Parse(s, NumberStyles.Float, Inv);

        static string F(double x, string fmt = "F2") => x.ToString(fmt, Inv);

        static double ArcsecDiff(double a, double b) => Math.Abs(Angles.Norm180(a - b)) * 3600.0;

        sealed class Worst
        {
            public double Value;
            public string At = "";
            public int N;
            public void Add(double v, string at) { N++; if (v >= Value) { Value = v; At = at; } }
            public override string ToString() => F(Value) + " (" + At + ")";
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

        static double ParseIsoUt(string iso) => UtTime.FromCalendar(
            int.Parse(iso.Substring(0, 4), Inv), int.Parse(iso.Substring(5, 2), Inv), int.Parse(iso.Substring(8, 2), Inv),
            int.Parse(iso.Substring(11, 2), Inv), int.Parse(iso.Substring(14, 2), Inv), double.Parse(iso.Substring(17), Inv));

        // ================================================================ frames

        static IEnumerable<TestCaseData> FrameCases()
        {
            double[] lats = { -89.5, -51.3, -33.9, 0.0, 12.5, 40.7, 64.1, 89.9 };
            double[] lons = { -179.9, -74.0, 0.0, 18.4, 128.0, 180.0 };
            double[] uts = { UtTime.FromCalendar(2001, 2, 11, 23, 5, 0), UtTime.FromCalendar(2024, 6, 2, 8, 30, 0),
                             UtTime.FromCalendar(2039, 12, 31, 4, 0, 0) };
            int k = 0;
            foreach (double ut in uts)
                foreach (double lat in lats)
                {
                    double lon = lons[k++ % lons.Length];
                    yield return new TestCaseData(ut, lat, lon).SetName("Frame ut=" + F(ut, "F3") + " lat=" + lat + " lon=" + lon);
                }
        }

        [TestCaseSource(nameof(FrameCases))]
        public void EquatorToHorizonIsAnOrthonormalReflection(double ut, double lat, double lon)
        {
            Mat3d m = Sky.EquatorOfDateToHorizon(ut, lat, lon);
            Assert.That(m.Determinant, Is.EqualTo(-1.0).Within(1e-12), "determinant");
            Mat3d p = m * m.Transposed;
            Mat3d id = Mat3d.Identity;
            Assert.That(Math.Abs(p.M00 - id.M00) + Math.Abs(p.M01) + Math.Abs(p.M02) + Math.Abs(p.M10)
                        + Math.Abs(p.M11 - 1) + Math.Abs(p.M12) + Math.Abs(p.M20) + Math.Abs(p.M21) + Math.Abs(p.M22 - 1),
                        Is.LessThan(1e-13), "M M^T = I");
            Mat3d inv = Sky.HorizonToEquatorOfDate(ut, lat, lon) * m;
            Assert.That(Math.Abs(inv.M00 - 1) + Math.Abs(inv.M11 - 1) + Math.Abs(inv.M22 - 1), Is.LessThan(1e-13), "inverse");

            // The north celestial pole stands due north at altitude = latitude.
            Vec3d pole = m.Mul(new Vec3d(0, 0, 1));
            Sky.AltAz(pole, out double alt, out double az);
            Assert.That(alt, Is.EqualTo(lat).Within(1e-9), "pole altitude");
            if (lat < 89.9999) Assert.That(Angles.Norm180(az), Is.EqualTo(0.0).Within(1e-9), "pole azimuth");
            Assert.That(pole.X, Is.EqualTo(0.0).Within(1e-15), "pole has no east component");
        }

        [TestCaseSource(nameof(FrameCases))]
        public void StarVectorThroughMatrixMatchesHcZn(double ut, double lat, double lon)
        {
            // Every navigational star's apparent place of date, rotated by the matrix, gives the Hc/Zn that
            // SightReduction.HcZn computes from the same star's GHA (= GHA Aries + SHA) and Dec.
            Mat3d m = Sky.EquatorOfDateToHorizon(ut, lat, lon);
            StarEpoch e = StarEpoch.At(ut);
            double ghaAries = Almanac.GhaAries(ut);
            double worst = 0.0;
            for (int i = 0; i < NavStars.Count; i++)
            {
                Vec3d v = StarPlace.ApparentOfDate(in NavStars.All[i], in e);
                Sky.AltAz(m.Mul(v), out double alt, out double az);
                Almanac.Star(i, in e, out double sha, out double dec);
                SightReduction.HcZn(lat, dec, SightReduction.Lha(ghaAries + sha, lon), out double hc, out double zn);
                worst = Math.Max(worst, Math.Abs(alt - hc) * 3600.0);
                if (Math.Abs(hc) < 89.99 && Math.Abs(lat) < 89.99) worst = Math.Max(worst, ArcsecDiff(az, zn) * Angles.Cosd(hc));
            }
            Assert.That(worst, Is.LessThan(1e-6), "arcsec");
        }

        [Test]
        public void StarPlaceDiffersFromGeocentricOnlyByDiurnalAberration()
        {
            var o = Observer.Standard(-41.0, 128.3, 10.0);
            double ut = UtTime.FromCalendar(2024, 6, 2, 8, 30, 0);
            double worst = 0.0;
            for (int i = 0; i < NavStars.Count; i++)
            {
                Horizontal h = Sky.Star(i, ut, o);
                Vec3d a = Sky.Direction(h.AltTrue, h.Azimuth), b = Sky.Direction(h.Hc, h.Zn);
                worst = Math.Max(worst, Math.Acos(Math.Min(1.0, Vec3d.Dot(a, b))) * Angles.RadToDeg * 3600.0);
            }
            Console.WriteLine("Star topocentric vs geocentric direction, worst " + F(worst, "F3") + " arcsec (diurnal aberration bound 0.32\" cos lat)");
            Assert.That(worst, Is.LessThanOrEqualTo(0.33 * Angles.Cosd(41.0)));
        }

        [Test]
        public void TwilightLimits()
        {
            Assert.AreEqual(TwilightPhase.Day, Sky.Twilight(10.0));
            Assert.AreEqual(TwilightPhase.Day, Sky.Twilight(-50.0 / 60.0));
            Assert.AreEqual(TwilightPhase.Civil, Sky.Twilight(-50.0 / 60.0 - 1e-9));
            Assert.AreEqual(TwilightPhase.Civil, Sky.Twilight(-6.0));
            Assert.AreEqual(TwilightPhase.Nautical, Sky.Twilight(-6.0001));
            Assert.AreEqual(TwilightPhase.Nautical, Sky.Twilight(-12.0));
            Assert.AreEqual(TwilightPhase.Astronomical, Sky.Twilight(-12.0001));
            Assert.AreEqual(TwilightPhase.Astronomical, Sky.Twilight(-18.0));
            Assert.AreEqual(TwilightPhase.Night, Sky.Twilight(-18.0001));
        }

        [Test]
        public void SkyFrameMatchesStaticEntryPoints()
        {
            var frame = new SkySnapshot();
            double ut = UtTime.FromCalendar(2031, 3, 14, 19, 45, 12);
            var o = new Observer(-12.5, -150.25, 3.0, 25.0, 1003.0);
            frame.Update(ut, o);
            foreach (NavBody b in (NavBody[])Enum.GetValues(typeof(NavBody)))
            {
                Horizontal s = Sky.Body(b, ut, o), f = frame.Body(b);
                Assert.AreEqual(s.AltTrue, f.AltTrue, 1e-12);
                Assert.AreEqual(s.AltApparent, f.AltApparent, 1e-12);
                Assert.AreEqual(s.Azimuth, f.Azimuth, 1e-12);
                Assert.AreEqual(s.Hc, f.Hc, 1e-12);
                Vec3d d1 = Sky.BodyDirection(b, ut, o, true), d2 = frame.BodyDirection(b, true);
                Assert.AreEqual(0.0, (d1 - d2).Length, 1e-14);
                Assert.AreEqual(Sky.BodySemiDiameterTopocentricArcmin(b, ut, o), frame.BodySemiDiameterTopocentricArcmin(b), 1e-12);
            }
            for (int i = 0; i < NavStars.Count; i++)
                Assert.AreEqual(Sky.Star(i, ut, o).AltTrue, frame.Star(i).AltTrue, 1e-12);
            Assert.AreEqual(Sky.SunAltitude(ut, o), frame.SunAltitude, 1e-12);

            var o2 = Observer.Standard(55.0, 10.0, 2.5);
            frame.SetObserver(o2);
            Assert.AreEqual(Sky.Body(NavBody.Moon, ut, o2).AltTrue, frame.Body(NavBody.Moon).AltTrue, 1e-12);
            Assert.AreEqual(Sky.Star(26, ut, o2).Azimuth, frame.Star(26).Azimuth, 1e-12);

            // Refracted direction keeps the azimuth and lifts the altitude to AltApparent.
            Sky.AltAz(frame.BodyDirection(NavBody.Sun, true), out double alt, out double az);
            Assert.AreEqual(frame.Body(NavBody.Sun).AltApparent, alt, 1e-12);
            Assert.AreEqual(frame.Body(NavBody.Sun).Azimuth, az, 1e-9);
        }

        [Test]
        public void MoonSemiDiameterIsAugmentedWithAltitude()
        {
            // Topocentric SD exceeds the geocentric (0.2724 HP) by about SD sin(h) sin(HP): 0.25-0.3' at the zenith.
            double ut = UtTime.FromCalendar(2024, 6, 2, 11, 0, 0);
            BodyAlmanac geo = Almanac.Body(NavBody.Moon, ut);
            EqualAltitudeCircle.GeographicalPosition(geo.Gha, geo.Dec, out double gpLat, out double gpLon);
            Horizontal zen = Sky.Body(NavBody.Moon, ut, Observer.Standard(gpLat, gpLon, 0.0));
            double expected = geo.SdArcmin * Angles.Sind(geo.HpArcmin / 60.0);
            Console.WriteLine("Moon SD geocentric " + F(geo.SdArcmin, "F3") + "', at GP (alt " + F(zen.AltTrue) + ") "
                + F(zen.SemiDiameterArcmin, "F3") + "'");
            Assert.That(zen.SemiDiameterArcmin - geo.SdArcmin, Is.EqualTo(expected).Within(0.02));
        }

        // ================================================================ JPL Horizons topocentric

        public sealed class TopoRow
        {
            public string Utc;
            public NavBody Body;
            public double LatDeg, LonDeg, AltKm, RaDeg, DecDeg, AzDeg, ElAirlessDeg, ElRefractedDeg, Dut1S;
            public double Ut1 => ParseIsoUt(Utc) + Dut1S / 86400.0;
            public Observer Observer => Observer.Standard(LatDeg, LonDeg, AltKm * 1000.0);
            public bool Past => string.CompareOrdinal(Utc, "2026-11-23") < 0;
            public override string ToString() => Utc.Substring(0, 10) + " " + Body + " " + LatDeg + "," + LonDeg;
        }

        static List<TopoRow> topo;

        static List<TopoRow> Topo()
        {
            if (topo != null) return topo;
            var dut1 = new Dictionary<string, double>();
            foreach (string[] r in Tsv.ReadRows(FixturePath.Of("horizons_geocentric.tsv")))
                if (r[0] != "utc_iso") dut1[r[0]] = Num(r[6]);
            var list = new List<TopoRow>();
            foreach (string[] r in Tsv.ReadRows(FixturePath.Of("horizons_topocentric.tsv")))
            {
                if (r[0] == "utc_iso") continue;
                if (!TryBody(r[5], out NavBody body)) throw new FormatException("body " + r[5]);
                list.Add(new TopoRow
                {
                    Utc = r[0], Body = body, LatDeg = Num(r[2]), LonDeg = Num(r[3]), AltKm = Num(r[4]),
                    RaDeg = Num(r[6]), DecDeg = Num(r[7]), AzDeg = Num(r[8]), ElAirlessDeg = Num(r[9]),
                    ElRefractedDeg = Num(r[10]), Dut1S = dut1[r[0]],
                });
            }
            return topo = list;
        }

        static IEnumerable<TestCaseData> TopoCases()
        {
            foreach (TopoRow r in Topo()) yield return new TestCaseData(r).SetName("Horizons topo " + r);
        }

        static void TopoErrors(TopoRow r, out double azArcsec, out double elArcsec, out double raArcsec, out double decArcsec)
        {
            Observer o = r.Observer;
            Horizontal h = Sky.Body(r.Body, r.Ut1, o);
            elArcsec = Math.Abs(h.AltTrue - r.ElAirlessDeg) * 3600.0;
            azArcsec = ArcsecDiff(h.Azimuth, r.AzDeg) * Angles.Cosd(r.ElAirlessDeg); // on-sky
            Vec3d eq = Sky.HorizonToEquatorOfDate(r.Ut1, o.LatDeg, o.LonDeg).Mul(Sky.BodyDirection(r.Body, r.Ut1, o, false));
            eq.ToSpherical(out double ra, out double dec);
            raArcsec = ArcsecDiff(ra, r.RaDeg) * Angles.Cosd(r.DecDeg);
            decArcsec = Math.Abs(dec - r.DecDeg) * 3600.0;
        }

        [TestCaseSource(nameof(TopoCases))]
        public void TopocentricAzElMatchHorizons(TopoRow r)
        {
            TopoErrors(r, out double az, out double el, out double ra, out double dec);
            Assert.That(el / 60.0, Is.LessThanOrEqualTo(ContractArcmin), "elevation, arcmin");
            Assert.That(az / 60.0, Is.LessThanOrEqualTo(ContractArcmin), "azimuth (on sky), arcmin");
            Assert.That(ra / 60.0, Is.LessThanOrEqualTo(ContractArcmin), "topocentric RA (on sky), arcmin");
            Assert.That(dec / 60.0, Is.LessThanOrEqualTo(ContractArcmin), "topocentric Dec, arcmin");
        }

        [Test]
        public void HorizonsTopocentricSummary()
        {
            Console.WriteLine("Sky.Body vs JPL Horizons topocentric airless apparent (8 instants x 4 sites), worst in arcsec.");
            Console.WriteLine("  az is the on-sky azimuth error (x cos el). Past = before the EOP data end 2026-11-23; later");
            Console.WriteLine("  instants use Horizons' frozen UT1-UTC and TT-UTC, so they partly compare delta-T models.");
            double worst = 0.0;
            foreach (NavBody body in new[] { NavBody.Sun, NavBody.Moon, NavBody.Venus })
            {
                Worst az = new Worst(), el = new Worst(), ra = new Worst(), dec = new Worst(), azP = new Worst(), elP = new Worst();
                foreach (TopoRow r in Topo())
                {
                    if (r.Body != body) continue;
                    TopoErrors(r, out double a, out double e, out double rr, out double d);
                    string at = r.ToString();
                    az.Add(a, at); el.Add(e, at); ra.Add(rr, at); dec.Add(d, at);
                    if (r.Past) { azP.Add(a, at); elP.Add(e, at); }
                    worst = Math.Max(worst, Math.Max(Math.Max(a, e), Math.Max(rr, d)));
                }
                Console.WriteLine(body.ToString().PadRight(6) + " all: az " + az + " el " + el + " RA " + ra + " Dec " + dec);
                Console.WriteLine("       past only: az " + azP + " el " + elP);
            }

            // Refraction, information only: our standard-atmosphere lift vs Horizons' approximate refraction model.
            double[] edges = { 0.0, 2.0, 5.0, 15.0, 45.0, 90.0 };
            var bands = new Worst[edges.Length - 1];
            for (int i = 0; i < bands.Length; i++) bands[i] = new Worst();
            foreach (TopoRow r in Topo())
            {
                if (r.ElRefractedDeg < 0.0) continue;
                double ours = Corrections.ApparentFromTrueAltitude(r.ElAirlessDeg) - r.ElAirlessDeg;
                double theirs = r.ElRefractedDeg - r.ElAirlessDeg;
                for (int i = 0; i < bands.Length; i++)
                    if (r.ElRefractedDeg >= edges[i] && r.ElRefractedDeg < edges[i + 1])
                        bands[i].Add(Math.Abs(ours - theirs) * 3600.0, r.ToString() + " el " + F(r.ElRefractedDeg));
            }
            Console.WriteLine("Refraction lift, ours (Almanac R0, 10 C 1010 hPa) vs Horizons refracted elevation, information only:");
            for (int i = 0; i < bands.Length; i++)
                Console.WriteLine("  apparent " + edges[i] + "-" + edges[i + 1] + " deg: n=" + bands[i].N + " worst |diff| " + bands[i] + " arcsec");
            Assert.That(worst / 60.0, Is.LessThanOrEqualTo(ContractArcmin));
        }

        // ================================================================ USNO celnav: Hc/Zn and altitude corrections

        public sealed class UsnoRow
        {
            public string Utc, Name;
            public NavBody Body;
            public int Star = -1; // nav star index, or -1 for a solar-system body
            public double Ut1, LatDeg, LonDeg, GhaDeg, DecDeg, HcDeg, ZnDeg, Refr, Sd, Pa, Sum;
            public bool Corrected;

            public string Category =>
                Star < 0 ? Body.ToString() : (Star == 0 ? "Polaris" : "Stars");

            public override string ToString() => Utc + " " + Name + " " + LatDeg + "," + LonDeg;
        }

        static List<UsnoRow> usno;

        static List<UsnoRow> Usno()
        {
            if (usno != null) return usno;
            var list = new List<UsnoRow>();
            foreach (string[] r in Tsv.ReadRows(FixturePath.Of("usno_celnav.tsv")))
            {
                if (r[0] == "utc_iso") continue;
                var row = new UsnoRow
                {
                    Utc = r[0], Name = r[3], Ut1 = ParseIsoUt(r[0]), LatDeg = Num(r[1]), LonDeg = Num(r[2]),
                    GhaDeg = Num(r[5]), DecDeg = Num(r[6]), HcDeg = Num(r[7]), ZnDeg = Num(r[8]),
                    Corrected = r[9] == "true", Refr = Num(r[10]), Sd = Num(r[11]), Pa = Num(r[12]), Sum = Num(r[13]),
                };
                if (!TryBody(r[3], out row.Body))
                {
                    row.Star = NavStars.IndexOf(r[3]);
                    if (row.Star < 0) throw new FormatException("unknown USNO object " + r[3]);
                }
                list.Add(row);
            }
            return usno = list;
        }

        static IEnumerable<TestCaseData> UsnoCases()
        {
            foreach (UsnoRow r in Usno()) yield return new TestCaseData(r).SetName("USNO HcZn " + r);
        }

        static Horizontal OurPlace(UsnoRow r)
        {
            var o = Observer.Standard(r.LatDeg, r.LonDeg, 0.0);
            return r.Star < 0 ? Sky.Body(r.Body, r.Ut1, o) : Sky.Star(r.Star, r.Ut1, o);
        }

        [TestCaseSource(nameof(UsnoCases))]
        public void GeocentricHcZnMatchUsno(UsnoRow r)
        {
            Horizontal h = OurPlace(r);
            Assert.That(Math.Abs(h.Hc - r.HcDeg) * 60.0, Is.LessThanOrEqualTo(ContractArcmin), "Hc, arcmin");
            Assert.That(ArcsecDiff(h.Zn, r.ZnDeg) / 60.0 * Angles.Cosd(r.HcDeg), Is.LessThanOrEqualTo(ContractArcmin), "Zn (on sky), arcmin");
        }

        /// <summary>Our Corrections chain for an observation from the AP at sea level, standard atmosphere, lower limb.</summary>
        static SightBreakdown OurCorrections(UsnoRow r, Horizontal h, double haDeg)
        {
            BodyAlmanac b = r.Star < 0 ? Almanac.Body(r.Body, r.Ut1) : default;
            SextantSight s;
            if (r.Star >= 0) s = SextantSight.Star(haDeg, 0.0, 0.0);
            else if (r.Body == NavBody.Sun) s = new SextantSight(haDeg, 0.0, 0.0, Limb.Lower, b.HpArcmin, b.SdArcmin);
            else if (r.Body == NavBody.Moon) s = SextantSight.Moon(haDeg, 0.0, 0.0, Limb.Lower, b.HpArcmin, r.LatDeg, h.Zn);
            else s = SextantSight.Planet(haDeg, 0.0, 0.0, b.HpArcmin);
            return Corrections.Reduce(s);
        }

        [Test]
        public void UsnoSummary()
        {
            Console.WriteLine("Geocentric Hc/Zn from our ephemeris and star places vs USNO celnav (UT1, sea level), worst in arcmin.");
            Console.WriteLine("  Zn is the on-sky error (x cos Hc). Venus: USNO GHA/Dec are phase-corrected (centre of light), ours are the");
            Console.WriteLine("  centre of the disk, so the Venus row measures that phase offset; it is not hidden in another category.");
            var cats = new List<string> { "Sun", "Moon", "Venus", "Mars", "Jupiter", "Saturn", "Stars", "Polaris" };
            double worstNonVenus = 0.0, worstVenus = 0.0;
            foreach (string c in cats)
            {
                Worst hc = new Worst(), zn = new Worst();
                foreach (UsnoRow r in Usno())
                {
                    if (r.Category != c) continue;
                    Horizontal h = OurPlace(r);
                    double e1 = Math.Abs(h.Hc - r.HcDeg) * 60.0, e2 = ArcsecDiff(h.Zn, r.ZnDeg) / 60.0 * Angles.Cosd(r.HcDeg);
                    hc.Add(e1, r.ToString()); zn.Add(e2, r.ToString());
                    if (c == "Venus") worstVenus = Math.Max(worstVenus, Math.Max(e1, e2));
                    else worstNonVenus = Math.Max(worstNonVenus, Math.Max(e1, e2));
                }
                Console.WriteLine("  " + c.PadRight(8) + " n=" + hc.N + " Hc " + F(hc.Value, "F3") + " (" + hc.At + ")  Zn " + F(zn.Value, "F3") + " (" + zn.At + ")");
            }
            Assert.That(worstNonVenus, Is.LessThanOrEqualTo(ContractArcmin));
            Assert.That(worstVenus, Is.LessThanOrEqualTo(ContractArcmin));
        }

        [Test]
        public void UsnoAltitudeCorrectionsSummary()
        {
            // USNO: Ho = ha + Sum, Sum = Refr + SD (lower limb, Moon augmented) + PA, for an observation from the AP at sea
            // level in the standard atmosphere. For an observation from the AP, Ho = Hc, so ha = Hc - Sum (USNO's own
            // planning formula). Our Sum is Corrections.Reduce at that ha with our HP/SD (Moon: 0.2724 HP plus the OB term,
            // PA at the limb's apparent altitude, which carries the augmentation to first order).
            // Second check, independent of the Almanac formulas: Sky's rigorous apparent lower limb (topocentric centre
            // minus augmented SD, refracted point by point) against the same ha.
            Console.WriteLine("Altitude corrections vs USNO (arcmin). Bands by ha. 'Sky' = rigorous apparent lower limb vs USNO ha.");
            double[] edges = { 0.0, 5.0, 10.0, 90.1 };
            var cats = new List<string> { "Sun", "Moon", "Venus", "Mars", "Jupiter", "Saturn", "Stars", "Polaris" };
            double worstAbove10 = 0.0;
            for (int bnd = 0; bnd < edges.Length - 1; bnd++)
            {
                Console.WriteLine(" ha " + edges[bnd] + "-" + edges[bnd + 1] + " deg:");
                foreach (string c in cats)
                {
                    Worst sum = new Worst(), refr = new Worst(), pasd = new Worst(), sky = new Worst();
                    foreach (UsnoRow r in Usno())
                    {
                        if (r.Category != c || !r.Corrected) continue;
                        double ha = r.HcDeg - r.Sum;
                        if (ha < edges[bnd] || ha >= edges[bnd + 1]) continue;
                        Horizontal h = OurPlace(r);
                        SightBreakdown b = OurCorrections(r, h, ha);
                        double ourSum = (b.Ho - ha) * 60.0;
                        sum.Add(Math.Abs(ourSum - r.Sum * 60.0), r.ToString());
                        refr.Add(Math.Abs(b.RefractionArcmin - r.Refr * 60.0), r.ToString());
                        pasd.Add(Math.Abs(b.ParallaxArcmin + b.SemiDiameterArcmin - (r.Pa + r.Sd) * 60.0), r.ToString());
                        double limbTrue = h.AltTrue - (r.Star < 0 && (r.Body == NavBody.Sun || r.Body == NavBody.Moon) ? h.SemiDiameterArcmin / 60.0 : 0.0);
                        double limbApp = Corrections.ApparentFromTrueAltitude(limbTrue);
                        sky.Add(Math.Abs(limbApp - ha) * 60.0, r.ToString());
                        if (ha >= 10.0) worstAbove10 = Math.Max(worstAbove10, Math.Abs(ourSum - r.Sum * 60.0));
                    }
                    if (sum.N == 0) continue;
                    Console.WriteLine("   " + c.PadRight(8) + " n=" + sum.N + " Sum " + F(sum.Value, "F3") + "  Refr " + F(refr.Value, "F3")
                        + "  PA+SD " + F(pasd.Value, "F3") + "  Sky " + F(sky.Value, "F3") + "  (worst Sum at " + sum.At + ")");
                }
            }
            // Correction math within 0.1' of the reference. Asserted where both use the same refraction law
            // (ha >= 10 deg); below that the band rows above are the measurement.
            Assert.That(worstAbove10, Is.LessThanOrEqualTo(0.1));
        }

        // ================================================================ rigorous geometry vs the Almanac's formulas

        /// <summary>
        /// The residual a perfect player would see: the sky drawn by rigorous topocentric geometry, read by a perfect
        /// sextant (limb refracted point by point, dip, index error), reduced with the Almanac's formulas
        /// (PA = HP cos H + OB, SD = 0.2724 HP / almanac SD) gives Ho; Ho - Hc is the error of the formulas.
        /// </summary>
        internal static double FormulaResidualArcmin(NavBody body, Limb limb, double ut, in Observer o, out double altDeg)
        {
            BodyAlmanac b = Almanac.Body(body, ut);
            Horizontal h = Sky.Place(b.Gha, b.Dec, b.DistanceAu * 149597870.7, Sky.RadiusKm(body), o, out _);
            altDeg = h.Hc;
            double sdTopo = (body == NavBody.Sun || body == NavBody.Moon) ? h.SemiDiameterArcmin : 0.0;
            double limbTrue = h.AltTrue + (limb == Limb.Lower ? -sdTopo : (limb == Limb.Upper ? sdTopo : 0.0)) / 60.0;
            double ha = Corrections.ApparentFromTrueAltitude(limbTrue, o.TemperatureC, o.PressureHpa);
            const double ie = 1.3;
            double hs = ha + (Corrections.DipArcmin(o.HeightOfEyeM) + ie) / 60.0;
            SextantSight s;
            if (body == NavBody.Moon) s = SextantSight.Moon(hs, ie, o.HeightOfEyeM, limb, b.HpArcmin, o.LatDeg, h.Zn, o.TemperatureC, o.PressureHpa);
            else if (body == NavBody.Sun) s = new SextantSight(hs, ie, o.HeightOfEyeM, limb, b.HpArcmin, b.SdArcmin, o.TemperatureC, o.PressureHpa);
            else s = SextantSight.Planet(hs, ie, o.HeightOfEyeM, b.HpArcmin, o.TemperatureC, o.PressureHpa);
            return (Corrections.Reduce(s).Ho - h.Hc) * 60.0;
        }

        [Test]
        public void RigorousGeometryVsAlmanacFormulas()
        {
            var rng = new Random(20261123);
            Console.WriteLine("Ho (Almanac formulas applied to a perfect reading of the rigorous sky) - Hc, arcmin; 4000 random");
            Console.WriteLine("observers/times 2000-2040, both hemispheres, eye 2-20 m, -10..35 C, 980-1040 hPa; altitude bands of Hc.");
            double[] edges = { 5.0, 15.0, 45.0, 90.0 };
            double worstMoon = 0.0;
            foreach (NavBody body in (NavBody[])Enum.GetValues(typeof(NavBody)))
            {
                Limb[] limbs = body == NavBody.Moon || body == NavBody.Sun ? new[] { Limb.Lower, Limb.Upper, Limb.Center } : new[] { Limb.Center };
                foreach (Limb limb in limbs)
                {
                    var bands = new Worst[edges.Length - 1];
                    for (int i = 0; i < bands.Length; i++) bands[i] = new Worst();
                    double signedMax = 0.0;
                    int found = 0;
                    for (int t = 0; t < 4000 && found < 300; t++)
                    {
                        double ut = UtTime.FromCalendar(2000, 1, 1, 0, 0, 0) + rng.NextDouble() * 40.0 * 365.25;
                        BodyAlmanac b = Almanac.Body(body, ut);
                        // Place the observer so the body stands 5-88 deg high, at a random azimuth from its GP.
                        double zd = 2.0 + rng.NextDouble() * 83.0, az = rng.NextDouble() * 360.0;
                        EqualAltitudeCircle.GeographicalPosition(b.Gha, b.Dec, out double gpLat, out double gpLon);
                        EqualAltitudeCircle.Destination(gpLat, gpLon, az, zd, out double lat, out double lon);
                        var o = new Observer(lat, lon, 2.0 + 18.0 * rng.NextDouble(), -10.0 + 45.0 * rng.NextDouble(), 980.0 + 60.0 * rng.NextDouble());
                        double r = FormulaResidualArcmin(body, limb, ut, o, out double hc);
                        for (int i = 0; i < bands.Length; i++)
                            if (hc >= edges[i] && hc < edges[i + 1]) bands[i].Add(Math.Abs(r), F(hc) + " deg, lat " + F(lat, "F1"));
                        if (Math.Abs(r) > Math.Abs(signedMax)) signedMax = r;
                        if (body == NavBody.Moon) worstMoon = Math.Max(worstMoon, Math.Abs(r));
                        found++;
                    }
                    var line = body.ToString().PadRight(8) + limb.ToString().PadRight(7);
                    for (int i = 0; i < bands.Length; i++) line += " | " + edges[i] + "-" + edges[i + 1] + ": " + F(bands[i].Value, "F4");
                    Console.WriteLine(line + " | signed extreme " + F(signedMax, "F4"));
                }
            }
            Console.WriteLine("Moon worst |Ho - Hc| = " + F(worstMoon, "F4") + "'");
            Assert.That(worstMoon, Is.LessThanOrEqualTo(0.1), "Moon formula residual, arcmin (correction tolerance)");
        }

        // ================================================================ allocations (dotnet only)

#if !UNITY_5_3_OR_NEWER
        static long Bytes(Action a, int n)
        {
            a(); a();
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < n; i++) a();
            return (GC.GetAllocatedBytesForCurrentThread() - before) / n;
        }

        [Test]
        public void AllocationsPerEntryPoint()
        {
            double ut = UtTime.FromCalendar(2027, 5, 1, 3, 0, 0);
            var o = Observer.Standard(35.0, -40.0, 3.0);
            var frame = new SkySnapshot();
            frame.Update(ut, o);
            double sink = 0.0;
            Vec3d vs = default;
            var rows = new List<KeyValuePair<string, long>>
            {
                new KeyValuePair<string, long>("Sky.EquatorOfDateToHorizon(ut,..)", Bytes(() => sink += Sky.EquatorOfDateToHorizon(ut, 35, -40).M00, 50)),
                new KeyValuePair<string, long>("Sky.EquatorOfDateToHorizonFromGhaAries", Bytes(() => sink += Sky.EquatorOfDateToHorizonFromGhaAries(12.0, 35, -40).M00, 50)),
                new KeyValuePair<string, long>("Sky.Body(Sun)", Bytes(() => sink += Sky.Body(NavBody.Sun, ut, o).AltTrue, 50)),
                new KeyValuePair<string, long>("Sky.Body(Moon)", Bytes(() => sink += Sky.Body(NavBody.Moon, ut, o).AltTrue, 50)),
                new KeyValuePair<string, long>("Sky.Body(Venus)", Bytes(() => sink += Sky.Body(NavBody.Venus, ut, o).AltTrue, 50)),
                new KeyValuePair<string, long>("Sky.BodyDirection(Moon)", Bytes(() => vs = Sky.BodyDirection(NavBody.Moon, ut, o, true), 50)),
                new KeyValuePair<string, long>("Sky.Star(ut,..)", Bytes(() => sink += Sky.Star(7, ut, o).AltTrue, 50)),
                new KeyValuePair<string, long>("Sky.SunAltitude", Bytes(() => sink += Sky.SunAltitude(ut, o), 50)),
                new KeyValuePair<string, long>("Sky.FromGhaDec", Bytes(() => sink += Sky.FromGhaDec(100.0, 20.0, 57.0, o).AltTrue, 200)),
                new KeyValuePair<string, long>("Sky.Twilight", Bytes(() => sink += (int)Sky.Twilight(-7.0), 200)),
                new KeyValuePair<string, long>("SkySnapshot.Update", Bytes(() => frame.Update(ut, o), 20)),
                new KeyValuePair<string, long>("SkySnapshot.SetObserver", Bytes(() => frame.SetObserver(o), 200)),
                new KeyValuePair<string, long>("SkySnapshot.Body/BodyDirection", Bytes(() => { sink += frame.Body(NavBody.Moon).AltApparent; vs = frame.BodyDirection(NavBody.Moon, true); }, 200)),
                new KeyValuePair<string, long>("SkySnapshot.Star/StarDirection", Bytes(() => { sink += frame.Star(12).AltApparent; vs = frame.StarDirection(12, true); }, 200)),
            };
            Console.WriteLine("Bytes allocated per call (dotnet, GC.GetAllocatedBytesForCurrentThread):");
            foreach (var kv in rows) Console.WriteLine("  " + kv.Key.PadRight(40) + kv.Value);
            Assert.That(sink + vs.X, Is.Not.NaN);
            foreach (var kv in rows)
                if (kv.Key.StartsWith("SkySnapshot.S") || kv.Key.StartsWith("SkySnapshot.B") || kv.Key == "Sky.FromGhaDec"
                    || kv.Key == "Sky.Twilight" || kv.Key == "Sky.EquatorOfDateToHorizonFromGhaAries")
                    Assert.AreEqual(0L, kv.Value, kv.Key);
        }
#endif
    }
}
