using System;

namespace Landfall.Core
{
    /// <summary>
    /// Meridian passage: time of transit over a local or the Greenwich meridian from our ephemeris, the Almanac's
    /// printed "Mer. Pass." and equation of time, latitude from a meridian altitude, and longitude from the time of
    /// local apparent noon (4 s of time per arcminute of longitude). Degrees, UT as days since J2000.0, longitude
    /// east-positive, Dec north-positive.
    /// </summary>
    public static class MeridianPassage
    {
        /// <summary>Seconds of time per arcminute of longitude (360° in 24 h).</summary>
        public const double SecondsPerArcmin = 4.0;

        const double TransitToleranceDays = 0.001 / 86400.0; // 1 ms
        const int MaxIterations = 30;

        /// <summary>
        /// UT (days since J2000.0) of the meridian passage of `body` over longitude `lonEastDeg` nearest `utNear`:
        /// upper transit (LHA = 0°) or lower transit (LHA = 180°). "Nearest" is nearest in hour angle, i.e. within
        /// about half a day of `utNear`. Solved by iteration on the geocentric GHA from <see cref="Almanac.Body"/>
        /// (the Almanac's quantity; topocentric parallax shifts the Moon's apparent transit by up to a few seconds) to
        /// 1 ms.
        /// </summary>
        public static double TransitUt(NavBody body, double utNear, double lonEastDeg, bool upper = true)
        {
            double rate = body == NavBody.Moon ? 347.8 : 360.0; // approximate GHA rate, degrees per day
            return Solve(t => Almanac.Body(body, t).Gha, rate, utNear, lonEastDeg, upper);
        }

        /// <summary>
        /// UT of the meridian passage of navigational star `starIndex` (0 = Polaris, 1..57) over `lonEastDeg`
        /// nearest `utNear` (LHA star = GHA Aries + SHA + longitude = 0°, or 180° for lower transit), to 1 ms.
        /// </summary>
        public static double StarTransitUt(int starIndex, double utNear, double lonEastDeg, bool upper = true)
        {
            return Solve(t =>
            {
                Almanac.Star(starIndex, t, out double sha, out _);
                return Almanac.GhaAries(t) + sha;
            }, 360.9856, utNear, lonEastDeg, upper);
        }

        /// <summary>
        /// UT hours in [0, 24) of the upper (or lower) transit of `body` over the Greenwich meridian on a UT calendar
        /// date (unrounded); NaN if there is none that day (the Moon, about once a month).
        /// </summary>
        public static double GreenwichMerPassHours(NavBody body, int year, int month, int day, bool upper = true)
        {
            double ut0 = UtTime.FromCalendar(year, month, day, 0, 0, 0.0);
            double period = body == NavBody.Moon ? 360.0 / 347.8 : 1.0;
            double t = TransitUt(body, ut0 + 0.5, 0.0, upper);
            if (t < ut0) t = TransitUt(body, t + period, 0.0, upper);
            else if (t >= ut0 + 1.0) t = TransitUt(body, t - period, 0.0, upper);
            return t >= ut0 && t < ut0 + 1.0 ? (t - ut0) * 24.0 : double.NaN;
        }

        /// <summary>
        /// "Mer. Pass." as the Almanac prints it on the daily pages: the UT of upper transit over Greenwich on that
        /// date (or, for the Moon's "Lower" column, lower transit), rounded to the minute, in hours (NaN if none). For
        /// the planets the Almanac prints it for the middle day of each three-day page.
        /// </summary>
        public static double GreenwichMerPass(NavBody body, int year, int month, int day, bool upper = true) =>
            AlmanacRounding.Round(GreenwichMerPassHours(body, year, month, day, upper) * 60.0, 1.0) / 60.0;

        /// <summary>
        /// Equation of time at UT `ut`, minutes of time, signed as in the Almanac: apparent minus mean solar time,
        /// positive when the Sun is ahead of the mean sun (Sun's GHA − (UT − 12 h) × 15°). At 12h UT a positive value
        /// means the Sun transits Greenwich before 12h.
        /// </summary>
        public static double EquationOfTimeMin(double ut) =>
            Angles.Norm180(Almanac.Body(NavBody.Sun, ut).Gha - 360.0 * ut) * 4.0; // mean sun GHA = 360° × (ut + 0.5) + 180°

        /// <summary>
        /// Equation of time at 00h or 12h UT of a date, whole seconds of time, signed. The Almanac prints the magnitude
        /// as "mm ss" and shades negative values.
        /// </summary>
        public static int EquationOfTimePrintedSeconds(int year, int month, int day, bool at12h)
        {
            double ut = UtTime.FromCalendar(year, month, day, at12h ? 12 : 0, 0, 0.0);
            return (int)AlmanacRounding.Round(EquationOfTimeMin(ut) * 60.0, 1.0);
        }

        /// <summary>
        /// Latitude, degrees north, from the observed altitude Ho of a body at upper meridian passage and its
        /// declination (zenith-distance rule: Bowditch 2002 art. 2010, 2024 Vol. I art. 2012, Vol. II art. 716).
        /// z = 90° − Ho is measured from the body towards the zenith: if the body bears south at transit the observer
        /// is z north of it, L = Dec + z; if it bears north, L = Dec − z. With signed Dec this covers the three
        /// textbook cases (same name and L &gt; Dec, contrary name, same name and Dec &gt; L). For a transit below
        /// the pole use <see cref="LatitudeFromLowerTransit"/>.
        /// </summary>
        public static double LatitudeFromMeridianAltitude(double hoDeg, double decDeg, bool bodyBearsSouth)
        {
            double z = 90.0 - hoDeg;
            return bodyBearsSouth ? decDeg + z : decDeg - z;
        }

        /// <summary>
        /// Latitude, degrees north, from the observed altitude Ho of a circumpolar body at lower transit (below the
        /// elevated pole) and its declination: L = Ho + p with polar distance p = 90° − |Dec|, i.e.
        /// L = (180° − Dec) − z; same name as Dec (south when Dec is south).
        /// </summary>
        public static double LatitudeFromLowerTransit(double hoDeg, double decDeg)
        {
            double l = hoDeg + 90.0 - Math.Abs(decDeg);
            return decDeg < 0.0 ? -l : l;
        }

        /// <summary>
        /// Longitude, degrees east-positive in (−180, 180], from the observed UT of local meridian passage of a body:
        /// at local apparent noon LHA = 0, so longitude = −GHA (Bowditch 2002 art. 2011: "determine the Sun's GHA at
        /// that time; this is your longitude in the western hemisphere"). An error of 4 s in the time moves it 1′.
        /// </summary>
        public static double LongitudeFromTransitTime(NavBody body, double transitUt) =>
            Angles.Norm180(-Almanac.Body(body, transitUt).Gha);

        /// <summary>
        /// Longitude, degrees east-positive, from the time of local transit and the time of transit at Greenwich (both
        /// in hours of the same time scale, e.g. the LMT "Mer. Pass." and the observed time): 15° per hour of
        /// difference, 4 s per arcminute; a later local transit means west.
        /// </summary>
        public static double LongitudeFromTransitTime(double localTransitHours, double greenwichTransitHours) =>
            Angles.Norm180((greenwichTransitHours - localTransitHours) * 15.0);

        // Iterates t ← t − Norm180(LHA(t) − target) / rate until the step is below 1 ms. The first step picks the
        // transit nearest in hour angle; a fixed approximate rate converges linearly with ratio |1 − rate/true rate|
        // (≤ 0.03 for the Moon).
        static double Solve(Func<double, double> gha, double rate, double utNear, double lonEastDeg, bool upper)
        {
            double target = upper ? 0.0 : 180.0;
            double t = utNear;
            for (int i = 0; i < MaxIterations; i++)
            {
                double step = Angles.Norm180(gha(t) + lonEastDeg - target) / rate;
                t -= step;
                if (Math.Abs(step) < TransitToleranceDays) break;
            }
            return t;
        }
    }
}
