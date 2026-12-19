using System;
using System.Collections.Generic;

namespace Landfall.Core
{
    /// <summary>
    /// The Almanac's Polaris table method, as read for one sight: a0, a1, a2 in arcminutes (each as taken from the
    /// tables, i.e. rounded to 0.1′) and the latitude they give, Lat = Ho − 1° + a0 + a1 + a2.
    /// </summary>
    public readonly struct PolarisLatitude
    {
        /// <summary>First correction, arcmin (function of LHA Aries; interpolated in the 1° table, then rounded to 0.1′).</summary>
        public readonly double A0;

        /// <summary>Second correction, arcmin (LHA Aries column and latitude row, without interpolation).</summary>
        public readonly double A1;

        /// <summary>Third correction, arcmin (LHA Aries column and month, without interpolation).</summary>
        public readonly double A2;

        /// <summary>Latitude, degrees north.</summary>
        public readonly double Latitude;

        /// <summary>LHA Aries the tables were entered with, degrees in [0, 360).</summary>
        public readonly double LhaAries;

        /// <summary>Creates a value from its parts.</summary>
        public PolarisLatitude(double a0, double a1, double a2, double latitude, double lhaAries)
        {
            A0 = a0;
            A1 = a1;
            A2 = a2;
            Latitude = latitude;
            LhaAries = lhaAries;
        }
    }

    /// <summary>
    /// Latitude by Polaris: rigorous, and the Nautical Almanac's a0/a1/a2 table method computed from our own Polaris place.
    /// </summary>
    /// <remarks>
    /// The tables follow The Nautical Almanac 2019, Explanation sec. 9 (paraphrased in Bowditch 2024 Vol. II art. 718):
    /// Latitude − Ho = −p cos h + ½ p sin p sin²h tan(latitude), with p = 90° − Dec and h = LHA Aries + SHA of Polaris.
    /// a0 is both terms for the mean SHA and Dec of Polaris for the year at latitude 50°, plus 58.8′;
    /// a1 is the excess of the second term over its value at latitude 50° (mean place), plus 0.6′;
    /// a2 is the change of the first term from the mean place to the actual place, plus 0.6′; the constants sum to 1°.
    /// Assumptions where the texts are silent (each checked against the printed 1994 and 2019 tables in PolarisTests):
    /// the "mean values" for a year are halfway between the extreme values of the apparent place over the year,
    /// rounded as quoted. The Explanation gives 2019's as SHA 315°56′, Dec N89°20.7′ without saying how they are formed;
    /// this rule gives 315°56.3′, 89°20.71′ from our place, while the plain average of the daily apparent place gives
    /// 315°57.9′, 89°20.65′ and fits the printed 2019 a0 and a2 tables worse (RMS residual 0.048′ against 0.028′);
    /// the a1 and a2 columns, which the navigator takes without interpolation for a 10° range of LHA Aries, are
    /// evaluated at the middle of the range (e.g. 165° for 160°–169°); a2 for a month uses the place at the middle of
    /// the month (halfway between 0h UT on the 1st and 0h UT on the 1st of the next month); the azimuth table uses the
    /// mean place. Not a per-frame path: the first call for a year computes 365 apparent places (then cached).
    /// </remarks>
    public static class Polaris
    {
        /// <summary>Star index of Polaris in <see cref="NavStars"/>.</summary>
        public const int StarIndex = 0;

        /// <summary>Constant added to a0, arcmin (Explanation sec. 9).</summary>
        public const double A0ConstantArcmin = 58.8;

        /// <summary>Constant added to a1, arcmin.</summary>
        public const double A1ConstantArcmin = 0.6;

        /// <summary>Constant added to a2, arcmin.</summary>
        public const double A2ConstantArcmin = 0.6;

        /// <summary>Mean latitude for which a0 is computed, degrees.</summary>
        public const double A0LatitudeDeg = 50.0;

        /// <summary>Latitude rows of the printed a1 table, degrees.</summary>
        static readonly double[] A1LatitudeRows = { 0, 10, 20, 30, 40, 45, 50, 55, 60, 62, 64, 66, 68 };

        // ---------------------------------------------------------------- rigorous

        /// <summary>
        /// Latitude, degrees, from the observed altitude Ho of Polaris (sextant altitude fully corrected, i.e. true
        /// altitude), the UT (days since J2000.0) and longitude (east positive), using Polaris' apparent place at that UT.
        /// See <see cref="LatitudeRigorous(double, double, double, double)"/> for range and failure behaviour.
        /// </summary>
        public static double LatitudeRigorous(double hoDeg, double ut, double lonEastDeg)
        {
            Almanac.Star(StarIndex, ut, out double sha, out double dec);
            return LatitudeRigorous(hoDeg, SightReduction.Lha(Almanac.GhaAries(ut), lonEastDeg), sha, dec);
        }

        /// <summary>
        /// Latitude, degrees, solving the navigational triangle exactly for the latitude:
        /// sin Ho = sin φ sin δ + cos φ cos δ cos h (h = LHA Aries + SHA), i.e. R sin(φ + γ) = sin Ho with
        /// R = √(sin²δ + cos²δ cos²h), γ = atan2(cos δ cos h, sin δ); closed form, no iteration.
        /// Of the two solutions the one nearest Ho is returned (φ = asin(sin Ho / R) − γ).
        /// Valid wherever Polaris is a usable pole star: for Ho from about 0° up to about 89°, i.e. northern latitudes;
        /// it is exact (to rounding) for any true altitude, including negative ones, as long as the observer is not
        /// within p ≈ 0.7° of the pole, where Polaris can pass the zenith and the two solutions merge (the result there
        /// is ill-conditioned). Returns NaN when no latitude gives that altitude (|sin Ho| &gt; R).
        /// </summary>
        public static double LatitudeRigorous(double hoDeg, double lhaAriesDeg, double polarisShaDeg, double polarisDecDeg)
        {
            double h = lhaAriesDeg + polarisShaDeg;
            double a = Angles.Sind(polarisDecDeg);
            double b = Angles.Cosd(polarisDecDeg) * Angles.Cosd(h);
            double r = Math.Sqrt(a * a + b * b);
            double s = Angles.Sind(hoDeg) / r;
            if (Math.Abs(s) > 1.0) return double.NaN;
            return Math.Asin(s) * Angles.RadToDeg - Math.Atan2(b, a) * Angles.RadToDeg;
        }

        // ---------------------------------------------------------------- Almanac table method

        /// <summary>
        /// Latitude by the Almanac's table method, as a navigator works it, for a sight of Polaris with observed
        /// altitude Ho at UT `ut` (days since J2000.0), longitude `lonEastDeg`, and the DR latitude used to enter the
        /// a1 table. LHA Aries is taken from our GHA Aries. a0 is interpolated linearly between the 1° entries, each
        /// rounded to 0.1′, and the result rounded to 0.1′; a1 is the entry for the 10° column containing LHA Aries
        /// and the nearest latitude row (rows 0°–68°; outside, the end row); a2 is the entry for the column and the
        /// month of `ut`; all from the tables for the year of `ut`. Latitude = Ho − 1° + a0 + a1 + a2.
        /// </summary>
        public static PolarisLatitude LatitudeAlmanac(double hoDeg, double ut, double lonEastDeg, double approxLatDeg)
        {
            DateTime dt = UtTime.ToDateTime(ut);
            double lha = SightReduction.Lha(Almanac.GhaAries(ut), lonEastDeg);
            return LatitudeAlmanac(hoDeg, lha, approxLatDeg, dt.Year, dt.Month);
        }

        /// <summary>
        /// As <see cref="LatitudeAlmanac(double, double, double, double)"/> from LHA Aries directly, with the year and
        /// month that select the tables and the a2 row.
        /// </summary>
        public static PolarisLatitude LatitudeAlmanac(double hoDeg, double lhaAriesDeg, double approxLatDeg, int year, int month)
        {
            double lha = Angles.Norm360(lhaAriesDeg);
            double lo = Math.Floor(lha);
            double e0 = AlmanacRounding.Tenth(A0(lo, year));
            double e1 = AlmanacRounding.Tenth(A0(lo + 1.0, year));
            double a0 = AlmanacRounding.Tenth(e0 + (e1 - e0) * (lha - lo));
            double mid = ColumnMiddle(lha);
            double a1 = AlmanacRounding.Tenth(A1(mid, NearestLatitudeRow(approxLatDeg), year));
            double a2 = AlmanacRounding.Tenth(A2(mid, year, month));
            double lat = hoDeg + (a0 + a1 + a2 - 60.0) / 60.0;
            return new PolarisLatitude(a0, a1, a2, lat, lha);
        }

        /// <summary>
        /// a0, arcmin, unrounded: both terms of the formula for the mean place of Polaris for `year` at latitude 50°,
        /// plus 58.8′, at LHA Aries `lhaAriesDeg`. The printed table lists it for every 1° of LHA Aries.
        /// </summary>
        public static double A0(double lhaAriesDeg, int year)
        {
            MeanPlace(year, out double sha, out double dec);
            double p = PolarDistanceArcmin(dec), h = lhaAriesDeg + sha;
            return -p * Angles.Cosd(h) + SecondTerm(p, h, A0LatitudeDeg) + A0ConstantArcmin;
        }

        /// <summary>
        /// a1, arcmin, unrounded: the second term at latitude `latDeg` minus its value at 50° (mean place for `year`),
        /// plus 0.6′. The printed table gives one value per 10° column of LHA Aries (ours: evaluate at the column middle).
        /// </summary>
        public static double A1(double lhaAriesDeg, double latDeg, int year)
        {
            MeanPlace(year, out double sha, out double dec);
            double p = PolarDistanceArcmin(dec), h = lhaAriesDeg + sha;
            return SecondTerm(p, h, latDeg) - SecondTerm(p, h, A0LatitudeDeg) + A1ConstantArcmin;
        }

        /// <summary>
        /// a2, arcmin, unrounded, for a month: <see cref="A2AtTime"/> at the middle of the month (halfway between 0h UT
        /// on the 1st and 0h UT on the 1st of the next month).
        /// </summary>
        public static double A2(double lhaAriesDeg, int year, int month)
        {
            double a = UtTime.FromCalendar(year, month, 1, 0, 0, 0.0);
            double b = month == 12 ? UtTime.FromCalendar(year + 1, 1, 1, 0, 0, 0.0) : UtTime.FromCalendar(year, month + 1, 1, 0, 0, 0.0);
            return A2AtTime(lhaAriesDeg, 0.5 * (a + b));
        }

        /// <summary>
        /// a2, arcmin, unrounded, at an instant: the first term −p cos h for the apparent place of Polaris at `ut`
        /// minus the same for the mean place of the year of `ut`, plus 0.6′.
        /// </summary>
        public static double A2AtTime(double lhaAriesDeg, double ut)
        {
            MeanPlace(UtTime.ToDateTime(ut).Year, out double sha0, out double dec0);
            Almanac.Star(StarIndex, ut, out double sha, out double dec);
            double first = -PolarDistanceArcmin(dec) * Angles.Cosd(lhaAriesDeg + sha);
            double first0 = -PolarDistanceArcmin(dec0) * Angles.Cosd(lhaAriesDeg + sha0);
            return first - first0 + A2ConstantArcmin;
        }

        /// <summary>
        /// True azimuth of Polaris, degrees in [0, 360), for the mean place of `year`, at LHA Aries and latitude
        /// (what the Almanac's azimuth table gives, to 0.1°, per 10° column of LHA Aries).
        /// </summary>
        public static double Azimuth(double lhaAriesDeg, double latDeg, int year)
        {
            MeanPlace(year, out double sha, out double dec);
            SightReduction.HcZn(latDeg, dec, Angles.Norm360(lhaAriesDeg + sha), out _, out double zn);
            return zn;
        }

        /// <summary>
        /// Adopted mean SHA and Dec of Polaris for a calendar year, degrees: halfway between the extreme values of its
        /// apparent place at 0h UT over the days of the year, rounded to 1′ (SHA) and 0.1′ (Dec) as the Explanation
        /// quotes them (cached per year). See the class remarks for why this and not the plain average.
        /// </summary>
        public static void MeanPlace(int year, out double shaDeg, out double decDeg)
        {
            lock (MeanPlaces)
            {
                if (MeanPlaces.TryGetValue(year, out double[] cached))
                {
                    shaDeg = cached[0];
                    decDeg = cached[1];
                    return;
                }
            }
            double start = UtTime.FromCalendar(year, 1, 1, 0, 0, 0.0);
            int days = (int)Math.Round(UtTime.FromCalendar(year + 1, 1, 1, 0, 0, 0.0) - start);
            Almanac.Star(StarIndex, start, out double sha0, out _);
            double shaMin = double.MaxValue, shaMax = double.MinValue, decMin = double.MaxValue, decMax = double.MinValue;
            for (int d = 0; d < days; d++)
            {
                Almanac.Star(StarIndex, start + d, out double sha, out double dec);
                double ds = Angles.Norm180(sha - sha0); // SHA of Polaris swings by about ±0.6° over a year
                if (ds < shaMin) shaMin = ds;
                if (ds > shaMax) shaMax = ds;
                if (dec < decMin) decMin = dec;
                if (dec > decMax) decMax = dec;
            }
            shaDeg = Angles.Norm360(Math.Round((sha0 + 0.5 * (shaMin + shaMax)) * 60.0) / 60.0);
            decDeg = Math.Round(0.5 * (decMin + decMax) * 600.0) / 600.0;
            lock (MeanPlaces) MeanPlaces[year] = new[] { shaDeg, decDeg };
        }

        /// <summary>Middle LHA Aries of the 10° table column containing `lhaAriesDeg` (5°, 15°, …, 355°).</summary>
        public static double ColumnMiddle(double lhaAriesDeg) => Math.Floor(Angles.Norm360(lhaAriesDeg) / 10.0) * 10.0 + 5.0;

        /// <summary>The a1 latitude row nearest `latDeg` (the end rows outside 0°–68°).</summary>
        public static double NearestLatitudeRow(double latDeg)
        {
            double best = A1LatitudeRows[0];
            for (int i = 1; i < A1LatitudeRows.Length; i++)
                if (Math.Abs(A1LatitudeRows[i] - latDeg) < Math.Abs(best - latDeg)) best = A1LatitudeRows[i];
            return best;
        }

        static readonly Dictionary<int, double[]> MeanPlaces = new Dictionary<int, double[]>();

        static double PolarDistanceArcmin(double decDeg) => (90.0 - decDeg) * 60.0;

        // Second term ½ p sin p sin²h tan φ, arcmin (p in arcmin).
        static double SecondTerm(double pArcmin, double hDeg, double latDeg)
        {
            double sh = Angles.Sind(hDeg);
            return 0.5 * pArcmin * Math.Sin(pArcmin / 60.0 * Angles.DegToRad) * sh * sh * Angles.Tand(latDeg);
        }
    }
}
