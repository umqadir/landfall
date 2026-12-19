using System;
using System.Globalization;

namespace Landfall.Play
{
    /// <summary>The one display formatter for angles and positions on the desk: 41°23.6′ N.</summary>
    public static class DeskFormat
    {
        /// <summary>Unsigned degrees and decimal minutes, e.g. 41°23.6′. Minutes carry into degrees when they round to 60.</summary>
        public static string DegMin(double absDeg, int minuteDecimals = 1, int degreeDigits = 1)
        {
            absDeg = Math.Abs(absDeg);
            double scale = Math.Pow(10, minuteDecimals);
            double totalMin = Math.Round(absDeg * 60.0 * scale, MidpointRounding.AwayFromZero) / scale;
            int deg = (int)Math.Floor(totalMin / 60.0 + 1e-9);
            double min = totalMin - deg * 60.0;
            if (min < 0) min = 0;
            string minFmt = minuteDecimals > 0 ? "00." + new string('0', minuteDecimals) : "00";
            return deg.ToString(new string('0', Math.Max(1, degreeDigits)), CultureInfo.InvariantCulture) + "°" +
                   min.ToString(minFmt, CultureInfo.InvariantCulture) + "′";
        }

        public static string Latitude(double latDeg) => DegMin(latDeg) + (latDeg < 0 ? " S" : " N");

        public static string Longitude(double lonEastDeg) => DegMin(lonEastDeg, 1, 1) + (lonEastDeg < 0 ? " W" : " E");

        /// <summary>Signed altitude or angle, e.g. 41°23.6′ or −0°12.4′.</summary>
        public static string Angle(double deg) => (deg < 0 ? "−" : "") + DegMin(deg);

        /// <summary>Signed correction in arcminutes, e.g. +0.3′ or −2.9′.</summary>
        public static string Arcmin(double arcmin)
        {
            double r = Math.Round(arcmin, 1, MidpointRounding.AwayFromZero);
            return (r < 0 ? "−" : "+") + Math.Abs(r).ToString("0.0", CultureInfo.InvariantCulture) + "′";
        }

        /// <summary>Azimuth, e.g. 047.3°.</summary>
        public static string Azimuth(double znDeg)
        {
            double r = Math.Round(((znDeg % 360) + 360) % 360, 1, MidpointRounding.AwayFromZero);
            if (r >= 360) r = 0;
            return r.ToString("000.0", CultureInfo.InvariantCulture) + "°";
        }
    }
}
