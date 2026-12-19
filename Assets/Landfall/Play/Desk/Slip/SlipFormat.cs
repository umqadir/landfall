using System;
using System.Globalization;

namespace Landfall.Play
{
    /// <summary>Slip formats that <see cref="DeskFormat"/> does not have yet (candidates to move there).</summary>
    public static class SlipFormat
    {
        /// <summary>Chronometer time, e.g. 21:14:07.</summary>
        public static string Time(DateTime t) => t.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

        /// <summary>Hour angle (GHA, LHA) with three degree digits, e.g. 045°12.4′.</summary>
        public static string HourAngle(double deg)
        {
            deg %= 360.0;
            if (deg < 0) deg += 360.0;
            return DeskFormat.DegMin(deg, 1, 3);
        }

        /// <summary>Declination with its name after it, e.g. 38°47.1′ N.</summary>
        public static string Declination(double decDeg) => DeskFormat.DegMin(decDeg) + (decDeg < 0 ? " S" : " N");

        /// <summary>Intercept in nautical miles, toward (T, positive) or away (A), e.g. 3.2 T.</summary>
        public static string Intercept(double nm)
        {
            double r = Math.Round(nm, 1, MidpointRounding.AwayFromZero);
            return Math.Abs(r).ToString("0.0", CultureInfo.InvariantCulture) + (r < 0 ? " A" : " T");
        }
    }
}
