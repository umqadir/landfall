using System;

namespace Landfall.Core
{
    /// <summary>Converts between calendar UT and `ut` = days since J2000.0 (2000-01-01 12:00 UT).</summary>
    public static class UtTime
    {
        /// <summary>Julian Date of J2000.0.</summary>
        public const double J2000JulianDate = 2451545.0;

        static readonly long J2000Ticks = new DateTime(2000, 1, 1, 12, 0, 0, DateTimeKind.Utc).Ticks;

        /// <summary>Days since J2000.0 for a proleptic Gregorian UT date and time.</summary>
        public static double FromCalendar(int year, int month, int day, int hour, int minute, double second)
        {
            long days = DaysFromCivil(year, month, day) - 10957L; // 10957 = days from 1970-01-01 to 2000-01-01
            return days + (hour - 12) / 24.0 + minute / 1440.0 + second / 86400.0;
        }

        /// <summary>Days since J2000.0 for a UTC DateTime (Local kinds are converted first).</summary>
        public static double FromDateTime(DateTime utc)
        {
            if (utc.Kind == DateTimeKind.Local) utc = utc.ToUniversalTime();
            return (utc.Ticks - J2000Ticks) / (double)TimeSpan.TicksPerDay;
        }

        /// <summary>UTC DateTime for days since J2000.0, rounded to the nearest tick.</summary>
        public static DateTime ToDateTime(double ut) =>
            new DateTime(J2000Ticks + (long)Math.Round(ut * TimeSpan.TicksPerDay), DateTimeKind.Utc);

        /// <summary>Julian Date for days since J2000.0.</summary>
        public static double ToJulianDate(double ut) => ut + J2000JulianDate;

        // Days since 1970-01-01 in the proleptic Gregorian calendar (H. Hinnant's days_from_civil).
        static long DaysFromCivil(int y, int m, int d)
        {
            y -= m <= 2 ? 1 : 0;
            long era = (y >= 0 ? y : y - 399) / 400;
            long yoe = y - era * 400;
            long doy = (153 * (m + (m > 2 ? -3 : 9)) + 2) / 5 + d - 1;
            long doe = yoe * 365 + yoe / 4 - yoe / 100 + doy;
            return era * 146097 + doe - 719468;
        }
    }
}
