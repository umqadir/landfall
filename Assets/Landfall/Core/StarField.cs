using System;

namespace Landfall.Core
{
    /// <summary>
    /// Directions of every bright-catalog star in the equator-of-date frame, refreshed per frame for the renderer.
    /// Cheap path: linear proper motion on the unit sphere from J2000, first-order annual aberration, then one
    /// ICRS → true-of-date rotation (bias, precession, nutation). Parallax and light deflection are ignored, and the
    /// result is stored as float. Against <see cref="StarPlace.ApparentOfDate"/> on the same catalog entry the measured
    /// worst case (StarFieldTests, 2000–2040) is 0.03″ for stars more than 20° from the Sun and 1.8″ for stars next to
    /// the Sun (the omitted light deflection). Against the Hipparcos nav-star places the difference is dominated by BSC5
    /// itself: its 0.1 s / 1″ position precision, and for α Cen a system position about 6–7″ from component A.
    /// </summary>
    public sealed class StarField
    {
        /// <summary>Number of stars.</summary>
        public readonly int Count;

        /// <summary>The catalog entries, in field order.</summary>
        public readonly BrightStar[] Stars;

        /// <summary>Unit vectors x, y, z per star (3·Count), true equator and equinox of date; filled by Update.</summary>
        public readonly float[] DirectionsOfDate;

        /// <summary>V magnitude per star.</summary>
        public readonly float[] Magnitudes;

        /// <summary>B−V per star (NaN where the catalog has none).</summary>
        public readonly float[] ColorBV;

        /// <summary>
        /// For each navigational star index (0 = Polaris, 1..57 Almanac number), its index in this field, or −1 if not
        /// present. Matched by Henry Draper number (NavStars from Hipparcos I/239, field from BSC5).
        /// </summary>
        public readonly int[] NavStarFieldIndex;

        readonly double[] _u0;   // ICRS unit vectors at J2000 (3·Count)
        readonly double[] _pm;   // proper-motion displacement per day of TT, radians (3·Count)

        /// <summary>Builds the field once from the parsed catalog.</summary>
        public StarField(BrightStar[] stars)
        {
            Stars = stars;
            Count = stars.Length;
            DirectionsOfDate = new float[3 * Count];
            Magnitudes = new float[Count];
            ColorBV = new float[Count];
            _u0 = new double[3 * Count];
            _pm = new double[3 * Count];
            const double arcsecPerDayToRad = Math.PI / (180.0 * 3600.0) / 365.25;
            for (int i = 0; i < Count; i++)
            {
                BrightStar s = stars[i];
                double ra = s.RaDeg * Angles.DegToRad, dec = s.DecDeg * Angles.DegToRad;
                double sa = Math.Sin(ra), ca = Math.Cos(ra), sd = Math.Sin(dec), cd = Math.Cos(dec);
                double ma = s.PmRaCosDecArcsecYr * arcsecPerDayToRad, md = s.PmDecArcsecYr * arcsecPerDayToRad;
                _u0[3 * i] = cd * ca;
                _u0[3 * i + 1] = cd * sa;
                _u0[3 * i + 2] = sd;
                _pm[3 * i] = -ma * sa - md * sd * ca;
                _pm[3 * i + 1] = ma * ca - md * sd * sa;
                _pm[3 * i + 2] = md * cd;
                Magnitudes[i] = (float)s.Vmag;
                ColorBV[i] = (float)s.BV;
            }

            NavStarFieldIndex = new int[NavStars.Count];
            for (int k = 0; k < NavStars.Count; k++)
            {
                NavStarFieldIndex[k] = -1;
                int hd = NavStars.All[k].Hd;
                for (int i = 0; i < Count && hd != 0; i++)
                    if (stars[i].Hd == hd) { NavStarFieldIndex[k] = i; break; }
            }
        }

        /// <summary>Refills <see cref="DirectionsOfDate"/> for UT1 = ut (days since J2000.0).</summary>
        public void Update(double ut)
        {
            StarEpoch e = StarEpoch.At(ut);
            Update(in e);
        }

        /// <summary>Refills <see cref="DirectionsOfDate"/> for a precomputed epoch. Allocates nothing.</summary>
        public void Update(in StarEpoch e)
        {
            double dt = e.Tt;
            double vx = e.EarthVelC.X, vy = e.EarthVelC.Y, vz = e.EarthVelC.Z;
            Mat3d m = e.IcrsToTrueOfDate;
            double[] u0 = _u0, pm = _pm;
            float[] dst = DirectionsOfDate;
            for (int j = 0; j < 3 * Count; j += 3)
            {
                double x = u0[j] + pm[j] * dt;
                double y = u0[j + 1] + pm[j + 1] * dt;
                double z = u0[j + 2] + pm[j + 2] * dt;
                double d = x * vx + y * vy + z * vz;
                x += vx - d * x;
                y += vy - d * y;
                z += vz - d * z;
                double inv = 1.0 / Math.Sqrt(x * x + y * y + z * z);
                x *= inv; y *= inv; z *= inv;
                dst[j] = (float)(m.M00 * x + m.M01 * y + m.M02 * z);
                dst[j + 1] = (float)(m.M10 * x + m.M11 * y + m.M12 * z);
                dst[j + 2] = (float)(m.M20 * x + m.M21 * y + m.M22 * z);
            }
        }
    }
}
