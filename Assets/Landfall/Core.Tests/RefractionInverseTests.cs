using System;
using System.Globalization;
using NUnit.Framework;

namespace Landfall.Core.Tests
{
    /// <summary>Forward/inverse refraction consistency, monotonicity, the below-horizon continuation and the shader LUT.</summary>
    public class RefractionInverseTests
    {
        static readonly double[][] Conditions =
        {
            new[] { 10.0, 1010.0 }, new[] { -20.0, 1040.0 }, new[] { 35.0, 980.0 }, new[] { -3.0, 982.0 },
            new[] { 0.0, 1013.25 }, new[] { 40.0, 950.0 }, new[] { 10.0, 0.0 },
        };

        static string F(double v) => v.ToString("E2", CultureInfo.InvariantCulture);

        [Test]
        public void InverseMatchesForwardOnDenseGrid()
        {
            // Apparent -5 deg to 90 deg every 0.005 deg (19,001 points) at each condition.
            double worst = 0.0, worstAt = 0.0;
            foreach (double[] c in Conditions)
                for (int i = 0; i <= 19000; i++)
                {
                    double h = -5.0 + i * 0.005;
                    double t = Corrections.TrueFromApparentAltitude(h, c[0], c[1]);
                    double back = Corrections.ApparentFromTrueAltitude(t, c[0], c[1]);
                    double err = Math.Abs(back - h) * 60.0;
                    if (err > worst) { worst = err; worstAt = h; }
                }
            Console.WriteLine("forward(inverse) worst " + F(worst) + "' at apparent " + worstAt.ToString("F3", CultureInfo.InvariantCulture));
            Assert.That(worst, Is.LessThanOrEqualTo(0.001));
        }

        [Test]
        public void InverseIsExactInTrueAltitudeToo()
        {
            double worst = 0.0;
            foreach (double[] c in Conditions)
                for (int i = 0; i <= 9500; i++)
                {
                    double t = -5.0 + i * 0.01;
                    double h = Corrections.ApparentFromTrueAltitude(t, c[0], c[1]);
                    worst = Math.Max(worst, Math.Abs(Corrections.TrueFromApparentAltitude(h, c[0], c[1]) - t) * 60.0);
                }
            Console.WriteLine("inverse(forward) worst " + F(worst) + "'");
            Assert.That(worst, Is.LessThanOrEqualTo(0.001));
        }

        [Test]
        public void RefractionIsFiniteAndMonotoneEverywhere()
        {
            foreach (double[] c in Conditions)
            {
                double prevR = double.PositiveInfinity, prevT = double.NegativeInfinity;
                for (int i = 0; i <= 180000; i++)
                {
                    double h = -90.0 + i * 0.001;
                    double r = Corrections.RefractionArcmin(h, c[0], c[1]);
                    double t = Corrections.TrueFromApparentAltitude(h, c[0], c[1]);
                    Assert.That(double.IsNaN(r) || double.IsInfinity(r), Is.False, "R finite at " + h);
                    // Non-increasing (far below the horizon the continuation saturates to its limit in double precision).
                    if (c[1] > 0.0) Assert.That(r, Is.LessThanOrEqualTo(prevR), "R decreasing at " + h);
                    if (c[1] > 0.0 && h > -20.0 && i > 0) Assert.That(r, Is.LessThan(prevR), "R strictly decreasing at " + h);
                    Assert.That(t, Is.GreaterThan(prevT), "true altitude strictly increasing at " + h);
                    prevR = r; prevT = t;
                }
            }
        }

        [Test]
        public void ContinuationJoinsSmoothly()
        {
            double hj = Corrections.RefractionJoinAltDeg, d = 1e-6;
            double below = Corrections.RefractionR0Arcmin(hj - d), at = Corrections.RefractionR0Arcmin(hj), above = Corrections.RefractionR0Arcmin(hj + d);
            double slopeBelow = (at - below) / d, slopeAbove = (above - at) / d;
            Console.WriteLine("R0 at join " + at.ToString("F4", CultureInfo.InvariantCulture) + "', slope below/above "
                              + slopeBelow.ToString("F4", CultureInfo.InvariantCulture) + "/" + slopeAbove.ToString("F4", CultureInfo.InvariantCulture)
                              + " '/deg; limit far below " + Corrections.RefractionR0Arcmin(-90).ToString("F3", CultureInfo.InvariantCulture) + "'");
            Assert.AreEqual(slopeAbove, slopeBelow, 1e-3);
            Assert.That(Math.Abs(above - below), Is.LessThan(1e-4));
        }

        [Test]
        public void NoAirMeansNoRefraction()
        {
            Assert.AreEqual(0.0, Corrections.RefractionArcmin(0.0, 10.0, 0.0), 0.0);
            Assert.AreEqual(-0.3, Corrections.ApparentFromTrueAltitude(-0.3, 10.0, 0.0), 1e-12);
        }

        [Test]
        public void DefaultLutInterpolationError()
        {
            var lut = new float[Corrections.LutDefaultSize];
            double lo = Corrections.LutDefaultMinTrueAltDeg, hi = Corrections.LutDefaultMaxTrueAltDeg;
            Corrections.FillRefractionLut(lut, lo, hi, Corrections.StandardTemperatureC, Corrections.StandardPressureHpa);
            Assert.AreEqual(Corrections.ApparentFromTrueAltitude(lo) - lo, lut[0], 1e-7);
            Assert.AreEqual(Corrections.ApparentFromTrueAltitude(hi) - hi, lut[lut.Length - 1], 1e-7);
            double worst = 0.0, worstAt = 0.0, worstAbove0 = 0.0;
            int n = lut.Length;
            for (int i = 0; i <= 200000; i++)
            {
                double t = lo + (hi - lo) * i / 200000.0;
                double u = (t - lo) / (hi - lo) * (n - 1);
                int k = Math.Min((int)u, n - 2);
                double w = u - k;
                double interp = lut[k] * (1.0 - w) + lut[k + 1] * w;
                double exact = Corrections.ApparentFromTrueAltitude(t) - t;
                double err = Math.Abs(interp - exact) * 60.0;
                if (err > worst) { worst = err; worstAt = t; }
                if (t >= 0.0) worstAbove0 = Math.Max(worstAbove0, err);
            }
            Console.WriteLine("default LUT [" + lo + ", " + hi + "] deg x " + n + ": worst linear-interpolation error "
                              + worst.ToString("F4", CultureInfo.InvariantCulture) + "' at true " + worstAt.ToString("F3", CultureInfo.InvariantCulture)
                              + " deg; above true 0 deg " + worstAbove0.ToString("F4", CultureInfo.InvariantCulture) + "'");
            // Stated error for the recommended default (measured 0.0076' at true -1.89 deg, where the C1 continuation
            // joins; 0.0032' above true 0 deg): under 0.01'.
            Assert.That(worst, Is.LessThanOrEqualTo(0.01));
        }
    }
}
