using System;
using NUnit.Framework;

namespace Landfall.Core.Tests
{
    /// <summary>Reading decomposition, index error, and the reflected-view rotation proven from the two mirror reflections.</summary>
    public class SextantTests
    {
        [TestCase(51.0 + 28.4 / 60.0, 51, 28, 4)]
        [TestCase(0.0, 0, 0, 0)]
        [TestCase(-2.3 / 60.0, -1, 57, 7)]   // 2.3' off the arc: arc -1, drum 57.7'
        [TestCase(-1.0, -1, 0, 0)]
        [TestCase(-61.0 / 60.0, -2, 59, 0)]
        [TestCase(118.0 + 41.4 / 60.0, 118, 41, 4)]
        [TestCase(59.99 / 60.0, 1, 0, 0)]     // rounds to the 0.1' vernier
        public void DecomposeKnownReadings(double reading, int arc, int drum, int vernier)
        {
            Sextant.Decompose(reading, out int a, out int d, out int v);
            Assert.AreEqual(arc, a, "arc");
            Assert.AreEqual(drum, d, "drum");
            Assert.AreEqual(vernier, v, "vernier");
        }

        [Test]
        public void DecomposeComposeRoundTrip()
        {
            for (int tenths = -600 * 5; tenths <= 600 * 125; tenths++)
            {
                double reading = tenths / 600.0;
                Sextant.Decompose(reading, out int a, out int d, out int v);
                Assert.That(d, Is.InRange(0, 59));
                Assert.That(v, Is.InRange(0, 9));
                Assert.AreEqual(reading, Sextant.Compose(a, d, v), 1e-12);
            }
        }

        [Test]
        public void IndexErrorConventions()
        {
            // Horizons in line with the instrument reading 2.0' on the arc: IE = +2.0', it reads high.
            double ie = Sextant.IndexErrorFromZeroReading(2.0 / 60.0);
            Assert.AreEqual(2.0, ie, 1e-12);
            Assert.AreEqual(30.0 + 2.0 / 60.0, Sextant.ReadingForAngle(30.0, ie), 1e-12);
            Assert.AreEqual(30.0, Sextant.AngleFromReading(Sextant.ReadingForAngle(30.0, ie), ie), 1e-12);
            // Off the arc reads negative: IE = -1.5'.
            Assert.AreEqual(-1.5, Sextant.IndexErrorFromZeroReading(-1.5 / 60.0), 1e-12);
            // Reduce applies I = -IE (Bowditch's IC; the Almanac's I).
            var s = SextantSight.Star(30.0, ie, 0.0);
            Assert.AreEqual(30.0 - 2.0 / 60.0, Corrections.Reduce(s).Ha, 1e-12);
        }

        /// <summary>Unity horizon frame: +X east, +Y up, +Z north (left-handed); the algebra does not depend on it.</summary>
        [Test]
        public void ReflectedViewBringsAltitudeDownToHorizon()
        {
            var north = new Vec3d(0, 0, 1);
            var up = new Vec3d(0, 1, 0);
            Vec3d n = Sextant.FrameNormal(north, up);
            Mat3d m = Sextant.ReflectedViewRotation(30.0 + 2.0 / 60.0, 2.0 / 60.0, n);
            Vec3d src = m.Mul(north);
            Assert.AreEqual(0.0, src.X, 1e-12);
            Assert.AreEqual(Angles.Sind(30.0), src.Y, 1e-12);
            Assert.AreEqual(Angles.Cosd(30.0), src.Z, 1e-12);
            Assert.AreEqual(1.0, m.Determinant, 1e-12);
            // The frame normal is left unchanged.
            Vec3d nn = m.Mul(n);
            Assert.AreEqual(n.X, nn.X, 1e-12); Assert.AreEqual(n.Y, nn.Y, 1e-12); Assert.AreEqual(n.Z, nn.Z, 1e-12);
        }

        /// <summary>
        /// The simple rule (rotate the direct view about the frame normal by arm - IE) follows from the two reflections:
        /// with the index mirror turned by (arm - IE)/2 from parallel to the horizon mirror, Ref(n1) Ref(n2) equals
        /// ReflectedViewRotation, whatever the horizon mirror's orientation in the frame and the sextant's tilt.
        /// </summary>
        [Test]
        public void MirrorReflectionsGiveTheSimpleRule()
        {
            double worst = 0.0;
            var frames = new[]
            {
                (new Vec3d(0, 0, 1), new Vec3d(0, 1, 0)),                                     // vertical, looking north
                (new Vec3d(1, 0, 0), new Vec3d(0, 1, 0)),                                     // vertical, looking east
                (new Vec3d(0.3, 0.1, 0.9).Normalized, Mat3d.RotY(10).Mul(new Vec3d(0.2, 0.95, -0.1)).Normalized), // tilted
            };
            foreach (var (losRaw, upRaw) in frames)
            {
                Vec3d los = losRaw.Normalized;
                // Make 'up' perpendicular to the line of sight (it spans the frame plane with los).
                Vec3d up = (upRaw - los * Vec3d.Dot(upRaw, los)).Normalized;
                Vec3d n = Sextant.FrameNormal(los, up);
                foreach (double mirrorAngle in new[] { 20.0, 65.0, 110.0 })
                {
                    Vec3d n2 = Sextant.AxisAngle(n, mirrorAngle).Mul(los); // horizon-mirror normal in the frame plane
                    foreach (double arm in new[] { -4.0, 0.0, 0.5, 33.25, 89.9, 121.0 })
                        foreach (double ieDeg in new[] { -3.0 / 60.0, 0.0, 2.2 / 60.0 })
                        {
                            Vec3d n1 = Sextant.AxisAngle(n, (arm - ieDeg) / 2.0).Mul(n2);
                            Mat3d phys = Sextant.MirrorPairRotation(n1, n2);
                            Mat3d rule = Sextant.ReflectedViewRotation(arm, ieDeg, n);
                            worst = Math.Max(worst, MaxDiff(phys, rule));
                        }
                }
            }
            Console.WriteLine("two-mirror physics vs simple rule, worst element difference " + worst.ToString("E2"));
            Assert.That(worst, Is.LessThan(1e-12));
        }

        [Test]
        public void ReflectionIsAnInvolution()
        {
            Mat3d r = Sextant.Reflection(new Vec3d(0.2, -0.5, 0.8));
            Assert.That(MaxDiff(r * r, Mat3d.Identity), Is.LessThan(1e-14));
            Assert.AreEqual(-1.0, r.Determinant, 1e-12);
        }

        static double MaxDiff(Mat3d a, Mat3d b)
        {
            double[] x = new double[9], y = new double[9];
            a.CopyTo(x); b.CopyTo(y);
            double m = 0.0;
            for (int i = 0; i < 9; i++) m = Math.Max(m, Math.Abs(x[i] - y[i]));
            return m;
        }
    }
}
