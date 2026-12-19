using System;
using System.Collections.Generic;
using Landfall.Core;

namespace Landfall.Play
{
    /// <summary>
    /// Demo plot for screenshots and tests: three synthetic star sights computed with Core for a stated true position
    /// near the DR at a stated time (Ho = Hc at the true position), reduced at the DR, and their least-squares fix.
    /// </summary>
    public static class SheetDemo
    {
        /// <summary>Default UT of the demo (sheet.demo without a utc hook).</summary>
        public static readonly DateTime DefaultUtc = new DateTime(2026, 11, 23, 21, 30, 0, DateTimeKind.Utc);

        /// <summary>The true position is this far from the DR...</summary>
        public const double TrueOffsetNm = 6.5;
        /// <summary>...on this true bearing.</summary>
        public const double TrueBearingDeg = 52.0;
        /// <summary>Half length of each drawn line of position, nautical miles.</summary>
        public const double LopHalfLengthNm = 14.0;

        /// <summary>The demo's result.</summary>
        public sealed class Result
        {
            /// <summary>Sights in plotting order.</summary>
            public readonly List<SheetSight> Sights = new List<SheetSight>();
            /// <summary>Core sights and LOPs (reduced at the DR), parallel to <see cref="Sights"/>.</summary>
            public readonly List<Sight> CoreSights = new List<Sight>();
            /// <summary>Core lines of position, parallel to <see cref="Sights"/>.</summary>
            public readonly List<Lop> Lops = new List<Lop>();
            /// <summary>True position used to make the sights.</summary>
            public double TrueLatDeg, TrueLonDeg;
            /// <summary>Least-squares fix from the DR.</summary>
            public FixResult Fix;
        }

        /// <summary>
        /// Picks three navigational stars between 15° and 75° altitude at the true position, as evenly spread in
        /// azimuth as possible (brighter breaks ties), and plots them from the DR.
        /// </summary>
        public static Result Build(double drLatDeg, double drLonDeg, DateTime utc)
        {
            var r = new Result();
            EqualAltitudeCircle.Destination(drLatDeg, drLonDeg, TrueBearingDeg, TrueOffsetNm / SightReduction.NmPerDegree,
                out r.TrueLatDeg, out r.TrueLonDeg);
            double ut = UtTime.FromDateTime(utc);
            double ghaAries = Almanac.GhaAries(ut);

            var idx = new List<int>();
            var gha = new double[NavStars.Count];
            var dec = new double[NavStars.Count];
            var hc = new double[NavStars.Count];
            var zn = new double[NavStars.Count];
            for (int i = 1; i < NavStars.Count; i++)
            {
                Almanac.Star(i, ut, out double sha, out dec[i]);
                gha[i] = Angles.Norm360(ghaAries + sha);
                SightReduction.HcZn(r.TrueLatDeg, dec[i], SightReduction.Lha(gha[i], r.TrueLonDeg), out hc[i], out zn[i]);
                if (hc[i] >= 15.0 && hc[i] <= 75.0) idx.Add(i);
            }
            if (idx.Count < 3) throw new InvalidOperationException("SheetDemo: fewer than three navigational stars between 15° and 75°.");

            int b0 = -1, b1 = -1, b2 = -1;
            double best = double.NegativeInfinity;
            for (int a = 0; a < idx.Count; a++)
            for (int b = a + 1; b < idx.Count; b++)
            for (int c = b + 1; c < idx.Count; c++)
            {
                int i = idx[a], j = idx[b], k = idx[c];
                double gap = Math.Min(Gap(zn[i], zn[j]), Math.Min(Gap(zn[j], zn[k]), Gap(zn[i], zn[k])));
                double score = gap - 3.0 * (NavStars.All[i].Vmag + NavStars.All[j].Vmag + NavStars.All[k].Vmag);
                if (score > best) { best = score; b0 = i; b1 = j; b2 = k; }
            }

            var chosen = new[] { b0, b1, b2 };
            Array.Sort(chosen, (p, q) => zn[p].CompareTo(zn[q]));
            var sights = new Sight[3];
            for (int n = 0; n < 3; n++)
            {
                int i = chosen[n];
                var sight = new Sight(ut, gha[i], dec[i], hc[i]);
                sights[n] = sight;
                Lop lop = PositionFix.ComputeLop(sight, drLatDeg, drLonDeg);
                lop.EndPoints(LopHalfLengthNm, out double l1a, out double l1o, out double l2a, out double l2o);
                AltitudeCircle circle = AltitudeCircle.FromSight(gha[i], dec[i], hc[i]);
                r.CoreSights.Add(sight);
                r.Lops.Add(lop);
                r.Sights.Add(new SheetSight
                {
                    Label = NavStars.Names[i],
                    ColourIndex = n,
                    GpLatDeg = circle.GpLatDeg, GpLonDeg = circle.GpLonDeg, RadiusDeg = circle.RadiusDeg,
                    ApLatDeg = lop.ApLatDeg, ApLonDeg = lop.ApLonDeg, ZnDeg = lop.ZnDeg, InterceptNm = lop.InterceptNm,
                    FootLatDeg = lop.FootLatDeg, FootLonDeg = lop.FootLonDeg,
                    Lop1LatDeg = l1a, Lop1LonDeg = l1o, Lop2LatDeg = l2a, Lop2LonDeg = l2o,
                });
            }
            r.Fix = PositionFix.LeastSquares(sights, 3, drLatDeg, drLonDeg);
            return r;
        }

        static double Gap(double a, double b)
        {
            double d = Math.Abs(a - b) % 360.0;
            return d > 180.0 ? 360.0 - d : d;
        }
    }
}
