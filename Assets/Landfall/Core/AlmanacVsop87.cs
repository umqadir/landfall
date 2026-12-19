using System;

namespace Landfall.Core
{
    /// <summary>
    /// Heliocentric positions of the Earth and the four navigational planets from VSOP87B, truncated far less than
    /// Astronomy Engine's built-in series (term data in AlmanacVsop87Data.cs). The engine's truncated VSOP87 puts the
    /// planets 10″–20″ from JPL Horizons; this series brings them to the arcsecond level.
    /// </summary>
    static partial class AlmanacVsop87
    {
        const double DaysPerMillennium = 365250.0;
        const double TwoPi = 2.0 * Math.PI;

        /// <summary>Heliocentric position of the Earth, J2000 mean equator and equinox (EQJ), au, at TT days since J2000.0.</summary>
        internal static void Earth(double tt, out double x, out double y, out double z) =>
            Eval(EarthL, EarthB, EarthR, tt, out x, out y, out z);

        /// <summary>Heliocentric position of a planet (EQJ, au) at TT days since J2000.0.</summary>
        internal static void Planet(NavBody body, double tt, out double x, out double y, out double z)
        {
            switch (body)
            {
                case NavBody.Venus: Eval(VenusL, VenusB, VenusR, tt, out x, out y, out z); return;
                case NavBody.Mars: Eval(MarsL, MarsB, MarsR, tt, out x, out y, out z); return;
                case NavBody.Jupiter: Eval(JupiterL, JupiterB, JupiterR, tt, out x, out y, out z); return;
                case NavBody.Saturn: Eval(SaturnL, SaturnB, SaturnR, tt, out x, out y, out z); return;
                default: throw new ArgumentOutOfRangeException(nameof(body));
            }
        }

        static void Eval(double[][] ls, double[][] bs, double[][] rs, double tt, out double x, out double y, out double z)
        {
            // TT stands in for TDB (they differ by < 2 ms).
            double t = tt / DaysPerMillennium;
            double lon = Series(ls, t, true), lat = Series(bs, t, false), rad = Series(rs, t, false);

            double rcl = rad * Math.Cos(lat);
            double ex = rcl * Math.Cos(lon), ey = rcl * Math.Sin(lon), ez = rad * Math.Sin(lat);

            // VSOP87 dynamical ecliptic J2000 -> J2000 equator (EQJ); the same rotation Astronomy Engine applies to
            // its own VSOP87 series (VsopRotate in astronomy.cs).
            x = ex + 0.000000440360 * ey - 0.000000190919 * ez;
            y = -0.000000479966 * ex + 0.917482137087 * ey - 0.397776982902 * ez;
            z = 0.397776982902 * ey + 0.917482137087 * ez;
        }

        static double Series(double[][] powers, double t, bool angle)
        {
            double sum = 0.0, tPower = 1.0;
            for (int n = 0; n < powers.Length; n++)
            {
                double[] terms = powers[n];
                double s = 0.0;
                for (int i = 0; i < terms.Length; i += 3)
                    s += terms[i] * Math.Cos(terms[i + 1] + terms[i + 2] * t);
                double inc = s * tPower;
                if (angle) inc %= TwoPi;
                sum += inc;
                tPower *= t;
            }
            return sum;
        }
    }
}
