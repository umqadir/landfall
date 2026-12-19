using System;
using System.Globalization;
using NUnit.Framework;

namespace Landfall.Core.Tests
{
    /// <summary>Circles of equal altitude: GP and radius (Bowditch art. 2011), drawing points, and the two-circle fix.</summary>
    public class EqualAltitudeCircleTests
    {
        static double AngleDeg(in Vec3d a, in Vec3d b) => Math.Atan2(Vec3d.Cross(a, b).Length, Vec3d.Dot(a, b)) * Angles.RadToDeg;

        [Test]
        public void BowditchHighAltitudeSunGpAndRadius()
        {
            var rec = SrFixtures.Bowditch()["2024v1_2011_ex_high_alt_sun"];
            foreach (string sfx in new[] { "", "_2" })
            {
                double gha = SrFixtures.Angle(SrFixtures.Last(rec, "gha_total" + sfx));
                double dec = SrFixtures.Angle(SrFixtures.Last(rec, "dec_total" + sfx));
                double ho = SrFixtures.Angle(SrFixtures.Last(rec, "ho" + sfx));
                AltitudeCircle c = AltitudeCircle.FromSight(gha, dec, ho);
                Assert.That(c.GpLatDeg, Is.EqualTo(SrFixtures.Angle(SrFixtures.Last(rec, "gp_lat" + sfx))).Within(1e-12));
                Assert.That(c.GpLonDeg, Is.EqualTo(SrFixtures.Angle(SrFixtures.Last(rec, "gp_lon" + sfx))).Within(1e-12));
                Assert.That(c.RadiusDeg, Is.EqualTo(SrFixtures.Angle(SrFixtures.Last(rec, "zenith_distance" + sfx))).Within(1e-12));
                Assert.That(c.RadiusNm, Is.EqualTo(SrFixtures.Num(SrFixtures.Last(rec, "radius" + sfx))).Within(1e-9));
                Assert.That(EqualAltitudeCircle.RadiusNm(ho), Is.EqualTo(c.RadiusNm));
            }

            // East of Greenwich the GP longitude is 360 - GHA east.
            EqualAltitudeCircle.GeographicalPosition(300.0, -5.0, out double lat, out double lon);
            Assert.That(lat, Is.EqualTo(-5.0));
            Assert.That(lon, Is.EqualTo(60.0).Within(1e-12));
            EqualAltitudeCircle.GeographicalPosition(180.0, 0.0, out _, out lon);
            Assert.That(lon, Is.EqualTo(180.0));
        }

        [Test]
        public void BowditchHighAltitudeSunCircleFix()
        {
            // Bowditch 2024 vol 1 art. 2011: two Sun circles, the first advanced to the 1224 fix by moving its centre
            // (course 127, 18 kn). The printed answer 20 25.6'N 50 21.1'W lies on the first circle but about 17 nm
            // inside the second (its distance from GP2 is far from the printed 137.2 nm), so it cannot be the
            // intersection of the printed circles: a known source inconsistency, kept with that evidence. Our
            // intersection lies on both circles and is cross-checked against the least-squares running fix.
            var rec = SrFixtures.Bowditch()["2024v1_2011_ex_high_alt_sun"];
            double course = SrFixtures.Num(SrFixtures.Last(rec, "course")), speed = SrFixtures.Num(SrFixtures.Last(rec, "speed"));
            double drLat = SrFixtures.Angle(SrFixtures.Last(rec, "dr_lat")), drLon = SrFixtures.Angle(SrFixtures.Last(rec, "dr_lon"));
            double zt = SrFixtures.Num(SrFixtures.Last(rec, "zone_time"));
            double fixH = Math.Floor(zt / 100) + (zt % 100) / 60.0 - Math.Round(drLon / 15.0); // 50 W: zone +3
            var sights = new Sight[2];
            var circles = new AltitudeCircle[2];
            string[] sfx = { "", "_2" };
            for (int i = 0; i < 2; i++)
            {
                double h = SrFixtures.Hours(SrFixtures.Last(rec, "time_ut" + sfx[i]));
                double gha = SrFixtures.Angle(SrFixtures.Last(rec, "gha_total" + sfx[i]));
                double dec = SrFixtures.Angle(SrFixtures.Last(rec, "dec_total" + sfx[i]));
                double ho = SrFixtures.Angle(SrFixtures.Last(rec, "ho" + sfx[i]));
                sights[i] = new Sight(h / 24.0, gha, dec, ho);
                AltitudeCircle c = AltitudeCircle.FromSight(gha, dec, ho);
                Sailings.Advance(c.GpLatDeg, c.GpLonDeg, course, (fixH - h) * speed, out double gla, out double glo);
                circles[i] = new AltitudeCircle(gla, glo, c.RadiusDeg);
            }

            int n = EqualAltitudeCircle.Intersections(circles[0], circles[1], out Vec3d p1, out Vec3d p2);
            Assert.That(n, Is.EqualTo(2));
            Vec3d dr = EqualAltitudeCircle.ToVector(drLat, drLon);
            Vec3d fix = AngleDeg(p1, dr) < AngleDeg(p2, dr) ? p1 : p2;
            EqualAltitudeCircle.ToLatLon(fix, out double fLat, out double fLon);
            for (int i = 0; i < 2; i++)
            {
                Vec3d g = EqualAltitudeCircle.ToVector(circles[i].GpLatDeg, circles[i].GpLonDeg);
                Assert.That(AngleDeg(fix, g), Is.EqualTo(circles[i].RadiusDeg).Within(1e-9));
            }

            // Cross-check with the least-squares running fix. The two allow for the run differently: here the circle's
            // centre is moved on a rhumb line at the GP's latitude; the Almanac's section 10 moves the observer with
            // sec of the fix latitude. They differ by up to run * |sin C| * |sec(lat GP) - sec(lat fix)| (east-west
            // departure converted at two latitudes), which bounds the comparison.
            FixResult r = PositionFix.LeastSquares(sights, 2, drLat, drLon, course, speed, fixH / 24.0);
            double lsqVsCircles = AngleDeg(fix, EqualAltitudeCircle.ToVector(r.LatDeg, r.LonDeg)) * 60.0;
            double runs = (Math.Abs(fixH - sights[0].Ut * 24.0) + Math.Abs(fixH - sights[1].Ut * 24.0)) * speed;
            double modelBound = runs * Math.Abs(Angles.Sind(course))
                * Math.Abs(1.0 / Angles.Cosd(circles[0].GpLatDeg) - 1.0 / Angles.Cosd(fLat)) * Angles.Cosd(fLat) + PositionFix.ConvergedBelowNm;

            double ansLat = SrFixtures.Angle(SrFixtures.Last(rec, "fix_lat")), ansLon = SrFixtures.Angle(SrFixtures.Last(rec, "fix_lon"));
            Vec3d ans = EqualAltitudeCircle.ToVector(ansLat, ansLon);
            double off1 = AngleDeg(ans, EqualAltitudeCircle.ToVector(circles[0].GpLatDeg, circles[0].GpLonDeg)) * 60.0 - circles[0].RadiusNm;
            double off2 = AngleDeg(ans, EqualAltitudeCircle.ToVector(circles[1].GpLatDeg, circles[1].GpLonDeg)) * 60.0 - circles[1].RadiusNm;
            Console.WriteLine("Bowditch 2011 circle fix: ours " + SrFixtures.F(fLat, 4) + ", " + SrFixtures.F(fLon, 4)
                + "; least squares differs by " + lsqVsCircles.ToString("E2", CultureInfo.InvariantCulture)
                + " nm (bound " + SrFixtures.F(modelBound, 3) + " nm); printed answer is " + SrFixtures.F(off1, 1) + " nm from circle 1 and " + SrFixtures.F(off2, 1)
                + " nm from circle 2; ours is " + SrFixtures.F(AngleDeg(fix, ans) * 60.0, 1) + " nm from the printed answer");
            Assert.That(r.Converged, Is.True);
            Assert.That(lsqVsCircles, Is.LessThan(modelBound));
            Assert.That(Math.Abs(off2), Is.GreaterThan(10.0)); // the known inconsistency
        }

        [TestCase(41.0, -70.0, 25.0, 72)]
        [TestCase(90.0, 0.0, 30.0, 36)]
        [TestCase(-90.0, 45.0, 1.0, 16)]
        [TestCase(0.0, 180.0, 90.0, 360)]
        [TestCase(-20.0, 100.0, 0.01, 8)]
        [TestCase(60.0, -179.9, 120.0, 50)]
        public void FilledPointsLieOnTheCircleAtUniformBearings(double gpLat, double gpLon, double radius, int count)
        {
            var pts = new Vec3d[count];
            var lat = new double[count];
            var lon = new double[count];
            EqualAltitudeCircle.FillPoints(gpLat, gpLon, radius, pts, count);
            EqualAltitudeCircle.FillLatLon(gpLat, gpLon, radius, lat, lon, count);
            Vec3d g = EqualAltitudeCircle.ToVector(gpLat, gpLon);
            double worst = 0;
            for (int k = 0; k < count; k++)
            {
                Assert.That(pts[k].Length, Is.EqualTo(1.0).Within(1e-14));
                worst = Math.Max(worst, Math.Abs(AngleDeg(pts[k], g) - radius));
                Vec3d q = EqualAltitudeCircle.ToVector(lat[k], lon[k]);
                Assert.That(AngleDeg(pts[k], q), Is.LessThan(1e-9));
                Assert.That(lon[k], Is.GreaterThan(-180.0).And.LessThanOrEqualTo(180.0));
                if (Math.Abs(gpLat) < 89.0 && radius < 179.0)
                {
                    // Bearing from the GP to point k is 360 k / count (the azimuth of a body whose GP is point k).
                    SightReduction.HcZn(gpLat, lat[k], SightReduction.Lha(-lon[k], gpLon), out _, out double brg);
                    Assert.That(Math.Abs(SrFixtures.AngDiff(brg, 360.0 * k / count)), Is.LessThan(1e-7), "k " + k);
                }
            }

            Assert.That(worst, Is.LessThan(1e-9));
        }

        [Test]
        public void IntersectionsMatchLeastSquaresAndTheTruePosition()
        {
            // Self-consistency: Ho generated by HcZn at a known position.
            double lat = -12.5, lon = 77.3;
            double[] gha = { 200.0, 330.0 }, dec = { 30.0, -40.0 };
            var s = new Sight[2];
            var c = new AltitudeCircle[2];
            for (int i = 0; i < 2; i++)
            {
                SightReduction.HcZn(lat, dec[i], SightReduction.Lha(gha[i], lon), out double hc, out _);
                s[i] = new Sight(0.0, gha[i], dec[i], hc);
                c[i] = AltitudeCircle.FromSight(gha[i], dec[i], hc);
            }

            Assert.That(EqualAltitudeCircle.Intersections(c[0], c[1], out Vec3d p1, out Vec3d p2), Is.EqualTo(2));
            Vec3d truth = EqualAltitudeCircle.ToVector(lat, lon);
            Vec3d near = AngleDeg(p1, truth) < AngleDeg(p2, truth) ? p1 : p2;
            Assert.That(AngleDeg(near, truth) * 60.0, Is.LessThan(1e-6));

            FixResult r = PositionFix.LeastSquares(s, 2, lat + 0.6, lon + 0.6);
            Assert.That(AngleDeg(near, EqualAltitudeCircle.ToVector(r.LatDeg, r.LonDeg)) * 60.0, Is.LessThan(0.001));

            // Disjoint, tangent and concentric circles.
            var a = new AltitudeCircle(0.0, 0.0, 10.0);
            Assert.That(EqualAltitudeCircle.Intersections(a, new AltitudeCircle(0.0, 30.0, 10.0), out _, out _), Is.EqualTo(0));
            Assert.That(EqualAltitudeCircle.Intersections(a, new AltitudeCircle(0.0, 20.0, 10.0), out Vec3d t1, out _), Is.EqualTo(1));
            EqualAltitudeCircle.ToLatLon(t1, out double tl, out double tlo);
            Assert.That(Math.Abs(tl), Is.LessThan(1e-9));
            Assert.That(tlo, Is.EqualTo(10.0).Within(1e-9));
            Assert.That(EqualAltitudeCircle.Intersections(a, new AltitudeCircle(0.0, 0.0, 20.0), out _, out _), Is.EqualTo(0));
        }
    }
}
