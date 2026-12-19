using System;

namespace Landfall.Core
{
    /// <summary>
    /// Calculated altitude, azimuth and intercept, after The Nautical Almanac "Sight Reduction Procedures"
    /// (2019, pp. 277-283), section 6. Degrees throughout; longitude east-positive; Zn true, clockwise from north.
    /// </summary>
    public static class SightReduction
    {
        /// <summary>Nautical miles per degree of arc (1' = 1 nm), as the Almanac converts intercepts.</summary>
        public const double NmPerDegree = 60.0;

        /// <summary>Local hour angle LHA = GHA + Long (east-positive), in [0, 360) (Almanac section 6, step 1).</summary>
        public static double Lha(double ghaDeg, double lonEastDeg) => Angles.Norm360(ghaDeg + lonEastDeg);

        /// <summary>
        /// Calculated altitude Hc in [-90, 90] and true azimuth Zn in [0, 360).
        /// The Almanac computes sin Hc = S sin Lat + C cos Lat and A = cos^-1 X with
        /// X = (S cos Lat - C sin Lat)/cos Hc (S = sin Dec, C = cos Dec cos LHA), Z = A if LHA &gt; 180 else 360 - A.
        /// This evaluates the same quantities as the components of a unit vector (north = X cos Hc,
        /// east = -cos Dec sin LHA, up = sin Hc) and takes atan2 of them, so it is exact at the zenith,
        /// at the poles and on the meridian. North and up are formed with half-angle identities
        /// (north = sin(Dec - Lat) + 2 sin Lat cos Dec sin^2(LHA/2), up = cos(Dec - Lat) - 2 cos Lat cos Dec sin^2(LHA/2))
        /// to avoid cancellation near the zenith. At the exact zenith the azimuth is undefined and Zn = 0 is returned.
        /// </summary>
        public static void HcZn(double latDeg, double decDeg, double lhaDeg, out double hcDeg, out double znDeg)
        {
            SinCosDeg(latDeg, out double sl, out double cl);
            SinCosDeg(decDeg, out _, out double cd);
            SinCosDeg(lhaDeg, out double sh, out _);
            SinCosDeg(0.5 * Angles.Norm360(lhaDeg), out double sHalf, out _);
            SinCosDeg(decDeg - latDeg, out double sDiff, out double cDiff);

            double hav2 = 2.0 * sHalf * sHalf; // 1 - cos LHA
            double north = sDiff + sl * cd * hav2;
            double east = -cd * sh;
            double up = cDiff - cl * cd * hav2;

            double horiz = Math.Sqrt(north * north + east * east);
            hcDeg = Math.Atan2(up, horiz) * Angles.RadToDeg;
            double zn = Math.Atan2(east, north) * Angles.RadToDeg;
            if (zn < 0.0) zn += 360.0;
            if (zn >= 360.0) zn -= 360.0;
            znDeg = zn + 0.0; // turns -0 into +0
        }

        /// <summary>Intercept p = Ho - Hc in nautical miles; positive = toward the body, negative = away.</summary>
        public static double InterceptNm(double hoDeg, double hcDeg) => (hoDeg - hcDeg) * NmPerDegree;

        /// <summary>
        /// Sine and cosine of an angle in degrees, reduced by quadrant first so that multiples of 90 degrees give
        /// exact zeros and ones.
        /// </summary>
        internal static void SinCosDeg(double deg, out double s, out double c)
        {
            double q = Math.Round(deg / 90.0);
            double r = (deg - 90.0 * q) * Angles.DegToRad;
            double sr = Math.Sin(r), cr = Math.Cos(r);
            long iq = (long)q & 3;
            switch (iq)
            {
                case 0: s = sr; c = cr; break;
                case 1: s = cr; c = -sr; break;
                case 2: s = -sr; c = -cr; break;
                default: s = -cr; c = sr; break;
            }
        }
    }
}
