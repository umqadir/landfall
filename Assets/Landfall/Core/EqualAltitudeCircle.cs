using System;

namespace Landfall.Core
{
    /// <summary>A circle of equal altitude: centre at the body's geographical position, radius = zenith distance.</summary>
    public readonly struct AltitudeCircle
    {
        /// <summary>Latitude of the geographical position (= declination), degrees.</summary>
        public readonly double GpLatDeg;

        /// <summary>Longitude of the geographical position, east-positive (-180, 180], degrees.</summary>
        public readonly double GpLonDeg;

        /// <summary>Angular radius (zenith distance 90 - Ho), degrees.</summary>
        public readonly double RadiusDeg;

        /// <summary>Creates a circle from its centre and angular radius.</summary>
        public AltitudeCircle(double gpLatDeg, double gpLonDeg, double radiusDeg)
        {
            GpLatDeg = gpLatDeg;
            GpLonDeg = gpLonDeg;
            RadiusDeg = radiusDeg;
        }

        /// <summary>Radius in nautical miles.</summary>
        public double RadiusNm => RadiusDeg * SightReduction.NmPerDegree;

        /// <summary>The circle of a sight: GP from GHA and Dec, radius 90 - Ho.</summary>
        public static AltitudeCircle FromSight(double ghaDeg, double decDeg, double hoDeg)
        {
            EqualAltitudeCircle.GeographicalPosition(ghaDeg, decDeg, out double lat, out double lon);
            return new AltitudeCircle(lat, lon, EqualAltitudeCircle.RadiusDeg(hoDeg));
        }
    }

    /// <summary>
    /// Geographical position, radius and drawing points of circles of equal altitude, and the two-circle fix.
    /// Globe frame (Earth-fixed, right-handed): +Z north pole, +X latitude 0 longitude 0, +Y latitude 0 longitude 90 E.
    /// </summary>
    public static class EqualAltitudeCircle
    {
        const double TangentSep2 = 1e-14;

        /// <summary>Geographical position of a body: latitude = Dec, longitude = -GHA normalised east-positive.</summary>
        public static void GeographicalPosition(double ghaDeg, double decDeg, out double gpLatDeg, out double gpLonDeg)
        {
            gpLatDeg = decDeg;
            gpLonDeg = Angles.Norm180(-ghaDeg);
        }

        /// <summary>Angular radius 90 - Ho in degrees.</summary>
        public static double RadiusDeg(double hoDeg) => 90.0 - hoDeg;

        /// <summary>Radius 90 - Ho in nautical miles.</summary>
        public static double RadiusNm(double hoDeg) => (90.0 - hoDeg) * SightReduction.NmPerDegree;

        /// <summary>Unit vector of a latitude/longitude in the globe frame.</summary>
        public static Vec3d ToVector(double latDeg, double lonDeg)
        {
            SightReduction.SinCosDeg(latDeg, out double sp, out double cp);
            SightReduction.SinCosDeg(lonDeg, out double sl, out double cl);
            return new Vec3d(cp * cl, cp * sl, sp);
        }

        /// <summary>Latitude and east-positive longitude (-180, 180] of a globe-frame direction.</summary>
        public static void ToLatLon(in Vec3d v, out double latDeg, out double lonDeg)
        {
            latDeg = Math.Atan2(v.Z, Math.Sqrt(v.X * v.X + v.Y * v.Y)) * Angles.RadToDeg;
            double lon = Math.Atan2(v.Y, v.X) * Angles.RadToDeg;
            lonDeg = lon <= -180.0 ? lon + 360.0 : lon;
        }

        /// <summary>Point at angular distance <paramref name="distanceDeg"/> from a start on initial true bearing <paramref name="bearingDeg"/>.</summary>
        public static void Destination(double latDeg, double lonDeg, double bearingDeg, double distanceDeg,
                                       out double lat2Deg, out double lon2Deg)
        {
            Vec3d p = PointOnCircle(latDeg, lonDeg, distanceDeg, bearingDeg);
            ToLatLon(p, out lat2Deg, out lon2Deg);
        }

        /// <summary>
        /// Fills dst[0..count) with unit vectors (globe frame) on the circle, spaced uniformly in bearing from the GP:
        /// point k lies on true bearing 360 k / count from the GP. Allocation-free.
        /// </summary>
        public static void FillPoints(double gpLatDeg, double gpLonDeg, double radiusDeg, Vec3d[] dst, int count)
        {
            Basis(gpLatDeg, gpLonDeg, out Vec3d g, out Vec3d n, out Vec3d e);
            SightReduction.SinCosDeg(radiusDeg, out double sr, out double cr);
            double step = 360.0 / count;
            for (int k = 0; k < count; k++)
            {
                SightReduction.SinCosDeg(k * step, out double sb, out double cb);
                dst[k] = new Vec3d(
                    g.X * cr + (n.X * cb + e.X * sb) * sr,
                    g.Y * cr + (n.Y * cb + e.Y * sb) * sr,
                    g.Z * cr + (n.Z * cb + e.Z * sb) * sr);
            }
        }

        /// <summary>As <see cref="FillPoints"/>, but writes latitude and east-positive longitude in degrees.</summary>
        public static void FillLatLon(double gpLatDeg, double gpLonDeg, double radiusDeg,
                                      double[] latDeg, double[] lonDeg, int count)
        {
            double step = 360.0 / count;
            for (int k = 0; k < count; k++)
            {
                Vec3d p = PointOnCircle(gpLatDeg, gpLonDeg, radiusDeg, k * step);
                ToLatLon(p, out latDeg[k], out lonDeg[k]);
            }
        }

        /// <summary>
        /// Closed-form intersection of two circles on the unit sphere. Returns the number of intersections
        /// (0 when the circles do not meet or share a centre or antipodal centres, 1 when tangent, 2 otherwise).
        /// With two, p1 is the one to the left of the direction from GP1 to GP2 (seen from outside the sphere).
        /// </summary>
        public static int Intersections(in AltitudeCircle c1, in AltitudeCircle c2, out Vec3d p1, out Vec3d p2)
        {
            Vec3d g1 = ToVector(c1.GpLatDeg, c1.GpLonDeg);
            Vec3d g2 = ToVector(c2.GpLatDeg, c2.GpLonDeg);
            double a = Math.Cos(c1.RadiusDeg * Angles.DegToRad);
            double b = Math.Cos(c2.RadiusDeg * Angles.DegToRad);
            Vec3d nrm = Vec3d.Cross(g1, g2);
            double n2 = Vec3d.Dot(nrm, nrm);
            if (n2 < 1e-24)
            {
                p1 = default;
                p2 = default;
                return 0;
            }

            double c = Vec3d.Dot(g1, g2);
            double ca = (a - b * c) / n2;
            double cb = (b - a * c) / n2;
            Vec3d x = g1 * ca + g2 * cb;
            double sep2 = 1.0 - Vec3d.Dot(x, x); // squared half-separation of the two points (radians^2)
            if (sep2 < -TangentSep2)
            {
                p1 = default;
                p2 = default;
                return 0;
            }

            // Near tangency the half-separation carries an error of order sqrt(machine epsilon); below 1e-7 rad
            // (0.6 m) the circles are treated as touching at the foot point x.
            if (sep2 <= TangentSep2)
            {
                p1 = x.Normalized;
                p2 = p1;
                return 1;
            }

            double h = Math.Sqrt(sep2 / n2);
            p1 = (x + nrm * h).Normalized;
            p2 = (x - nrm * h).Normalized;
            return 2;
        }

        /// <summary>Position vector and local north and east unit vectors at a latitude/longitude (globe frame).</summary>
        internal static void Basis(double latDeg, double lonDeg, out Vec3d g, out Vec3d north, out Vec3d east)
        {
            SightReduction.SinCosDeg(latDeg, out double sp, out double cp);
            SightReduction.SinCosDeg(lonDeg, out double sl, out double cl);
            g = new Vec3d(cp * cl, cp * sl, sp);
            north = new Vec3d(-sp * cl, -sp * sl, cp);
            east = new Vec3d(-sl, cl, 0.0);
        }

        static Vec3d PointOnCircle(double latDeg, double lonDeg, double radiusDeg, double bearingDeg)
        {
            Basis(latDeg, lonDeg, out Vec3d g, out Vec3d n, out Vec3d e);
            SightReduction.SinCosDeg(radiusDeg, out double sr, out double cr);
            SightReduction.SinCosDeg(bearingDeg, out double sb, out double cb);
            return g * cr + (n * cb + e * sb) * sr;
        }
    }
}
