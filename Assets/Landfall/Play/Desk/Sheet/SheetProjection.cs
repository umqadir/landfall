using System;
using Landfall.Core;

namespace Landfall.Play
{
    /// <summary>
    /// A circle or straight line on the paper, in the form the plot shader evaluates: <see cref="Q"/> is the point of
    /// the curve nearest the paper origin (the view centre), <see cref="M"/> the unit normal there and <see cref="K"/>
    /// the signed curvature, so the curve's centre is Q + M / K (K = 0 is a straight line). Arc length s runs from Q
    /// toward T = (−M.y, M.x); a point is p(s) = Q + T sin(Ks)/K + M (1 − cos Ks)/K. An arc is the parameter range
    /// [<see cref="S0"/>, <see cref="S1"/>]; a whole circle has <see cref="Full"/> set. Paper metres.
    /// Every quantity stays of the order of the sheet size or is a curvature, so it is well conditioned in float at
    /// any zoom, and there is no switch between a "circle" and a "line" representation.
    /// </summary>
    public struct SheetCurve
    {
        /// <summary>Nearest point of the curve to the paper origin, paper metres.</summary>
        public double Qx, Qy;
        /// <summary>Unit normal at Q; the curve bends toward +M when K &gt; 0.</summary>
        public double Mx, My;
        /// <summary>Signed curvature, 1 / metres.</summary>
        public double K;
        /// <summary>Arc parameter range (metres along the curve from Q); S1 may exceed the half circumference when the arc wraps.</summary>
        public double S0, S1;
        /// <summary>True for a whole circle (S0 and S1 unused).</summary>
        public bool Full;

        /// <summary>Circumference 2π/|K|, or +∞ for a straight line.</summary>
        public double Circumference => K == 0.0 ? double.PositiveInfinity : 2.0 * Math.PI / Math.Abs(K);
    }

    /// <summary>
    /// Stereographic projection of the sphere onto the plotting sheet, centred on the view centre, north up, paper
    /// x east and y north, in metres. Conformal; every circle on the sphere (circles of equal altitude, meridians,
    /// parallels, great circles) maps exactly to a circle or a straight line on the paper, which is how the sheet
    /// draws them. All arithmetic is double. Pure rendering geometry: no navigation quantities are computed here.
    /// </summary>
    public static class SheetProjection
    {
        /// <summary>The view: centre and scale, with the tangent basis at the centre (globe frame of <see cref="EqualAltitudeCircle"/>).</summary>
        public readonly struct View
        {
            /// <summary>Centre latitude, degrees.</summary>
            public readonly double CentreLatDeg;
            /// <summary>Centre longitude, east-positive, degrees.</summary>
            public readonly double CentreLonDeg;
            /// <summary>Paper metres per radian of arc at the centre (the stereographic sphere diameter / 2).</summary>
            public readonly double MetresPerRadian;
            /// <summary>Unit vectors: centre, local east, local north.</summary>
            public readonly Vec3d C, E, N;

            /// <summary>Creates a view.</summary>
            public View(double centreLatDeg, double centreLonDeg, double metresPerRadian)
            {
                CentreLatDeg = centreLatDeg;
                CentreLonDeg = Angles.Norm180(centreLonDeg);
                MetresPerRadian = metresPerRadian;
                double sp = Math.Sin(centreLatDeg * Angles.DegToRad), cp = Math.Cos(centreLatDeg * Angles.DegToRad);
                double sl = Math.Sin(CentreLonDeg * Angles.DegToRad), cl = Math.Cos(CentreLonDeg * Angles.DegToRad);
                C = new Vec3d(cp * cl, cp * sl, sp);
                E = new Vec3d(-sl, cl, 0.0);
                N = new Vec3d(-sp * cl, -sp * sl, cp);
            }

            /// <summary>Paper metres per nautical mile at the centre.</summary>
            public double MetresPerNm => MetresPerRadian * Angles.DegToRad / SightReduction.NmPerDegree;
        }

        /// <summary>Paper metres per radian at the centre such that a great-circle distance of <paramref name="halfWidthNm"/>
        /// from the centre lands exactly <paramref name="halfWidthMetres"/> from it.</summary>
        public static double MetresPerRadianFor(double halfWidthNm, double halfWidthMetres)
        {
            double theta = halfWidthNm / SightReduction.NmPerDegree * Angles.DegToRad;
            return halfWidthMetres / (2.0 * Math.Tan(0.5 * theta));
        }

        /// <summary>Unit vector (globe frame) of a latitude/longitude.</summary>
        public static Vec3d ToVector(double latDeg, double lonDeg) => EqualAltitudeCircle.ToVector(latDeg, lonDeg);

        /// <summary>Paper position of a unit vector. Returns false (and a far point) at the antipode of the centre.</summary>
        public static bool Forward(in View v, in Vec3d p, out double x, out double y)
        {
            double den = 1.0 + Vec3d.Dot(p, v.C);
            if (den < 1e-15)
            {
                x = y = 1e15;
                return false;
            }
            double f = 2.0 * v.MetresPerRadian / den;
            x = f * Vec3d.Dot(p, v.E);
            y = f * Vec3d.Dot(p, v.N);
            return true;
        }

        /// <summary>Paper position of a latitude/longitude.</summary>
        public static bool Forward(in View v, double latDeg, double lonDeg, out double x, out double y) =>
            Forward(v, ToVector(latDeg, lonDeg), out x, out y);

        /// <summary>Unit vector (globe frame) of a paper position.</summary>
        public static Vec3d InverseVector(in View v, double x, double y)
        {
            double ux = x / v.MetresPerRadian, uy = y / v.MetresPerRadian;
            double s2 = ux * ux + uy * uy;
            double inv = 1.0 / (4.0 + s2);
            double a = (4.0 - s2) * inv, b = 4.0 * inv;
            return new Vec3d(v.C.X * a + (v.E.X * ux + v.N.X * uy) * b,
                             v.C.Y * a + (v.E.Y * ux + v.N.Y * uy) * b,
                             v.C.Z * a + (v.E.Z * ux + v.N.Z * uy) * b).Normalized;
        }

        /// <summary>Latitude and east-positive longitude of a paper position.</summary>
        public static void Inverse(in View v, double x, double y, out double latDeg, out double lonDeg) =>
            EqualAltitudeCircle.ToLatLon(InverseVector(v, x, y), out latDeg, out lonDeg);

        /// <summary>
        /// The paper image of the circle on the sphere at angular radius <paramref name="radiusDeg"/> (0..180) about
        /// <paramref name="axis"/> (unit). With d the angle from the axis to the view centre, the image is the curve
        /// with Q = 4 S sin((d+r)/2) sin((d−r)/2) / (sin d + sin r) along the axis's tangent direction at the
        /// centre and K = (cos d + cos r) / (2 S sin r), S = metres per radian (half-angle forms, so a circle passing
        /// near the centre loses no digits).
        /// </summary>
        public static SheetCurve Circle(in View v, in Vec3d axis, double radiusDeg)
        {
            double ge = Vec3d.Dot(axis, v.E), gn = Vec3d.Dot(axis, v.N), gc = Vec3d.Dot(axis, v.C);
            double sinD = Math.Sqrt(ge * ge + gn * gn);
            double d = Math.Atan2(sinD, gc);
            double r = radiusDeg * Angles.DegToRad;
            double mx, my;
            if (sinD > 1e-300) { mx = ge / sinD; my = gn / sinD; }
            else { mx = 1.0; my = 0.0; }
            double sinR = Math.Sin(r);
            double den = sinD + sinR;
            double t = den > 0.0 ? 4.0 * Math.Sin(0.5 * (d + r)) * Math.Sin(0.5 * (d - r)) / den : 0.0;
            double s = v.MetresPerRadian;
            double k = (Math.Cos(d) + Math.Cos(r)) / (2.0 * s * sinR);
            return new SheetCurve { Qx = s * t * mx, Qy = s * t * my, Mx = mx, My = my, K = k, Full = true };
        }

        /// <summary>The paper image of the shorter great-circle arc from <paramref name="a"/> to <paramref name="b"/> (unit vectors, not antipodal).</summary>
        public static SheetCurve GreatCircleArc(in View v, in Vec3d a, in Vec3d b)
        {
            Vec3d pole = Vec3d.Cross(a, b);
            if (Vec3d.Dot(pole, pole) < 1e-30)
            {
                // Degenerate (a == b): any great circle through a; a zero-length arc at a.
                Vec3d any = Math.Abs(a.Z) < 0.9 ? new Vec3d(0, 0, 1) : new Vec3d(1, 0, 0);
                pole = Vec3d.Cross(a, any);
            }
            SheetCurve c = Circle(v, pole.Normalized, 90.0);
            Forward(v, a, out double ax, out double ay);
            Forward(v, b, out double bx, out double by);
            Forward(v, (a + b).Normalized, out double mx, out double my);
            double sa = ArcParameter(c, ax, ay), sb = ArcParameter(c, bx, by), sm = ArcParameter(c, mx, my);
            double lo = Math.Min(sa, sb), hi = Math.Max(sa, sb);
            if (sm >= lo && sm <= hi) { c.S0 = lo; c.S1 = hi; }
            else { c.S0 = hi; c.S1 = lo + c.Circumference; }   // the arc passes through the far point of the circle
            c.Full = false;
            return c;
        }

        /// <summary>Arc parameter (metres from Q toward T, in (−C/2, C/2]) of the curve point nearest to (x, y).</summary>
        public static double ArcParameter(in SheetCurve c, double x, double y)
        {
            double wx = x - c.Qx, wy = y - c.Qy;
            double wt = -c.My * wx + c.Mx * wy, wm = c.Mx * wx + c.My * wy;
            double kw = c.K * Math.Sqrt(wx * wx + wy * wy);
            if (Math.Abs(kw) < 1e-9) return wt;
            return Math.Atan2(c.K * wt, 1.0 - c.K * wm) / c.K;
        }

        /// <summary>Point of the curve at arc parameter s.</summary>
        public static void PointAt(in SheetCurve c, double s, out double x, out double y)
        {
            double ks = c.K * s;
            double sn, cs1; // sin(ks)/k and (1 - cos ks)/k
            if (Math.Abs(ks) < 1e-6) { sn = s * (1.0 - ks * ks / 6.0); cs1 = 0.5 * s * ks; }
            else { double h = Math.Sin(0.5 * ks); sn = Math.Sin(ks) / c.K; cs1 = 2.0 * h * h / c.K; }
            x = c.Qx - c.My * sn + c.Mx * cs1;
            y = c.Qy + c.Mx * sn + c.My * cs1;
        }

        /// <summary>Unsigned distance from (x, y) to the whole curve (the form the shader evaluates, in double).</summary>
        public static double Distance(in SheetCurve c, double x, double y)
        {
            double wx = x - c.Qx, wy = y - c.Qy;
            double wm = c.Mx * wx + c.My * wy, w2 = wx * wx + wy * wy;
            return Math.Abs(c.K * w2 - 2.0 * wm) / (Math.Sqrt(Math.Max(0.0, 1.0 - 2.0 * c.K * wm + c.K * c.K * w2)) + 1.0);
        }

        /// <summary>Largest |s| for which the curve stays within <paramref name="radius"/> of the paper origin, or −1 when it never comes that close.</summary>
        public static double VisibleHalfRange(in SheetCurve c, double radius)
        {
            double q = c.Qx * c.Mx + c.Qy * c.My; // Q = q M
            if (Math.Abs(q) > radius) return -1.0;
            double half = c.K == 0.0 ? double.PositiveInfinity : Math.PI / Math.Abs(c.K);
            if (c.K == 0.0) return Math.Sqrt(radius * radius - q * q);
            // |p(s)|^2 grows monotonically from s = 0 to the far point; bisection.
            PointAt(c, half, out double fx, out double fy);
            if (fx * fx + fy * fy <= radius * radius) return half;
            double lo = 0.0, hi = half;
            for (int i = 0; i < 60; i++)
            {
                double mid = 0.5 * (lo + hi);
                PointAt(c, mid, out double x, out double y);
                if (x * x + y * y <= radius * radius) lo = mid; else hi = mid;
            }
            return lo;
        }
    }
}
