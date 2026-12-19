using System;
using Landfall.Core;
using Landfall.Play;
using NUnit.Framework;

namespace Landfall.Desk.Tests
{
    public class SheetProjectionTests
    {
        static readonly float[] Zooms = { 0f, 0.5f, 1f };
        const double SheetWidth = 0.44;

        static SheetProjection.View ViewAt(double lat, double lon, float zoom)
        {
            double hw = PlottingSheet.OceanHalfWidthNm * Math.Pow(PlottingSheet.FineHalfWidthNm / PlottingSheet.OceanHalfWidthNm, zoom);
            return new SheetProjection.View(lat, lon, SheetProjection.MetresPerRadianFor(hw, PlottingSheet.MapHalf.x));
        }

        static double AngleDeg(Vec3d a, Vec3d b) =>
            Math.Atan2(Vec3d.Cross(a, b).Length, Vec3d.Dot(a, b)) * Angles.RadToDeg;

        [Test]
        public void ForwardInverseRoundTrip()
        {
            var rnd = new Random(7);
            double worst = 0;
            foreach (float z in Zooms)
            {
                var v = ViewAt(40.0, -40.0, z);
                for (int i = 0; i < 2000; i++)
                {
                    // Points on and around the sheet, and far across the globe.
                    double x = (rnd.NextDouble() * 2 - 1) * (i % 2 == 0 ? 0.3 : 30.0);
                    double y = (rnd.NextDouble() * 2 - 1) * (i % 2 == 0 ? 0.3 : 30.0);
                    SheetProjection.Inverse(v, x, y, out double lat, out double lon);
                    Assert.That(SheetProjection.Forward(v, lat, lon, out double x2, out double y2), Is.True);
                    double err = Math.Sqrt((x - x2) * (x - x2) + (y - y2) * (y - y2)) / Math.Max(1.0, Math.Sqrt(x * x + y * y));
                    worst = Math.Max(worst, err);
                }
            }
            TestContext.WriteLine($"paper -> lat/lon -> paper worst relative error {worst:E2}");
            Assert.That(worst, Is.LessThan(1e-11));

            var v1 = ViewAt(36.0, -5.6, 1f);
            Assert.That(SheetProjection.Forward(v1, 36.0, -5.6, out double cx, out double cy), Is.True);
            Assert.That(Math.Abs(cx) + Math.Abs(cy), Is.LessThan(1e-12), "view centre maps to the sheet centre");
            // Half width: a point HalfWidthNm due east along the great circle lands on the neat line.
            EqualAltitudeCircle.Destination(36.0, -5.6, 90.0, 0.5, out double la, out double lo);
            SheetProjection.Forward(v1, la, lo, out double ex, out double ey);
            Assert.That(ex, Is.EqualTo(PlottingSheet.MapHalf.x).Within(1e-12));
            Assert.That(ey, Is.EqualTo(0.0).Within(1e-12));
        }

        [Test]
        public void SphereCirclesMapToPaperCircles()
        {
            var demo = SheetDemo.Build(40.0, -40.0, SheetDemo.DefaultUtc);
            const int n = 720;
            var lat = new double[n];
            var lon = new double[n];
            double worst = 0;
            foreach (float z in Zooms)
            {
                var v = ViewAt(40.0, -40.0, z);
                foreach (var s in demo.Sights)
                {
                    // The sight's circle of equal altitude, and a small circle near the centre, a parallel and a meridian.
                    Check(v, s.GpLatDeg, s.GpLonDeg, s.RadiusDeg);
                }
                Check(v, 40.2, -39.8, 0.3);
                Check(v, 90.0, 0.0, 50.0);
                Check(v, 0.0, -40.0 + 90.0, 90.0);
            }
            TestContext.WriteLine($"sphere circle points off their paper circle: worst {worst:E2} m ({worst / SheetWidth:E2} sheet widths)");
            Assert.That(worst, Is.LessThan(1e-9 * SheetWidth));

            void Check(SheetProjection.View v, double gpLat, double gpLon, double r)
            {
                var c = SheetProjection.Circle(v, SheetProjection.ToVector(gpLat, gpLon), r);
                EqualAltitudeCircle.FillLatLon(gpLat, gpLon, r, lat, lon, n);
                for (int i = 0; i < n; i++)
                {
                    if (!SheetProjection.Forward(v, lat[i], lon[i], out double x, out double y)) continue;
                    if (Math.Sqrt(x * x + y * y) > 10.0) continue; // far off the sheet: nothing is drawn there
                    worst = Math.Max(worst, SheetProjection.Distance(c, x, y));
                }
            }
        }

        [Test]
        public void CurvatureFormAgreesWithCircleForm()
        {
            var rnd = new Random(11);
            double worst = 0;
            int compared = 0;
            foreach (float z in Zooms)
            {
                var v = ViewAt(40.0, -40.0, z);
                for (int i = 0; i < 200; i++)
                {
                    var axis = SheetProjection.ToVector(rnd.NextDouble() * 180 - 90, rnd.NextDouble() * 360 - 180);
                    var c = SheetProjection.Circle(v, axis, 1 + rnd.NextDouble() * 120);
                    if (c.K == 0 || 1.0 / Math.Abs(c.K) > 1e3) continue;   // circle form valid: moderate radius
                    double cx = c.Qx + c.Mx / c.K, cy = c.Qy + c.My / c.K, R = 1.0 / Math.Abs(c.K);
                    for (int j = 0; j < 50; j++)
                    {
                        double x = (rnd.NextDouble() * 2 - 1) * 0.25, y = (rnd.NextDouble() * 2 - 1) * 0.2;
                        double circleForm = Math.Abs(Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)) - R);
                        double curvatureForm = SheetProjection.Distance(c, x, y);
                        worst = Math.Max(worst, Math.Abs(circleForm - curvatureForm) / Math.Max(1.0, R));
                        compared++;
                    }
                    // Points generated along the curve lie on it, and their arc parameter comes back.
                    double s = (rnd.NextDouble() * 2 - 1) * Math.Min(0.3, Math.PI / Math.Abs(c.K) * 0.9);
                    SheetProjection.PointAt(c, s, out double px, out double py);
                    Assert.That(SheetProjection.Distance(c, px, py), Is.LessThan(1e-12 * Math.Max(1, R)));
                    Assert.That(SheetProjection.ArcParameter(c, px, py), Is.EqualTo(s).Within(1e-9 * Math.Max(1, R)));
                }
            }
            TestContext.WriteLine($"{compared} comparisons; worst disagreement {worst:E2} m");
            Assert.That(compared, Is.GreaterThan(1000));
            Assert.That(worst, Is.LessThan(1e-12));
        }

        [Test]
        public void GreatCircleArcSpansItsEnds()
        {
            var v = ViewAt(40.0, -40.0, 0.3f);
            var a = SheetProjection.ToVector(41.0, -42.0);
            var b = SheetProjection.ToVector(10.0, 60.0);
            var c = SheetProjection.GreatCircleArc(v, a, b);
            Assert.That(c.Full, Is.False);
            Assert.That(c.S1, Is.GreaterThan(c.S0));
            for (int i = 0; i <= 20; i++)
            {
                SheetProjection.PointAt(c, c.S0 + (c.S1 - c.S0) * i / 20, out double x, out double y);
                var p = SheetProjection.InverseVector(v, x, y);
                // Every point of the drawn arc lies between the ends on the great circle.
                Assert.That(AngleDeg(a, p) + AngleDeg(p, b), Is.EqualTo(AngleDeg(a, b)).Within(1e-9));
            }
        }
    }
}
