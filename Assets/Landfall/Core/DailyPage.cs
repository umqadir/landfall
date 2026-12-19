using System;

namespace Landfall.Core
{
    /// <summary>
    /// One day of the Nautical Almanac's daily pages, computed: hourly GHA Aries and GHA/Dec of the Sun, Moon and
    /// navigational planets for 0h..23h UT, with v, d, HP, SD, magnitude, SHA and meridian passages. Every value is
    /// held exactly (double) and as the Almanac prints it (the *Display arrays and fields, rounded to 0.1′, minutes
    /// of time, or seconds of time).
    /// </summary>
    /// <remarks>
    /// Definitions follow the Almanac's Explanation (2019 edition, sections 4, 6 and 18):
    /// v is the excess of the actual hourly change of GHA over the adopted rate (15° for the Sun and planets,
    /// 14°19.0′ for the Moon); d is the hourly change of Dec. For the Moon both are given for each hour (the change
    /// from that hour to the next); for the Sun and planets the Almanac prints mean values for the three days of a
    /// page, and here the mean is taken over the 72 hours from 0h of the previous day to 0h of the day after next,
    /// i.e. the page's values when this day is the middle day of a page.
    /// The Sun's GHA is not adjusted: the Explanation says the tabulated hourly GHA "have been adjusted to reduce to
    /// a minimum the error caused by treating v as negligible" but does not give the adjustment, so it cannot be
    /// reproduced from the text. Venus is the centre of the disk; the Almanac's phase correction is not applied.
    /// Not a per-frame path: Compute allocates.
    /// </remarks>
    public sealed partial class DailyPage
    {
        /// <summary>Tabulated hours per day.</summary>
        public const int Hours = 24;

        /// <summary>Adopted hourly GHA increase for the Moon, 14°19.0′, in degrees (Explanation sec. 6).</summary>
        public const double MoonAdoptedRateDeg = 14.0 + 19.0 / 60.0;

        /// <summary>Adopted hourly GHA increase for the Sun and planets, 15° precisely (Explanation sec. 6).</summary>
        public const double SunPlanetAdoptedRateDeg = 15.0;

        /// <summary>Number of star slots: 0 = Polaris, 1..57 = navigational star number.</summary>
        public const int StarCount = 58;

        /// <summary>Calendar date (UT) of the page.</summary>
        public readonly int Year, Month, Day;

        /// <summary>UT of 0h on this day, days since J2000.0.</summary>
        public readonly double Ut0;

        /// <summary>GHA Aries at 0h..23h, degrees; and as printed (0.1′).</summary>
        public readonly double[] GhaAries = new double[Hours], GhaAriesDisplay = new double[Hours];

        /// <summary>Time of transit of Aries over the Greenwich meridian, UT hours; as printed (0.1 minute).</summary>
        public double AriesMerPassHours { get; internal set; }
        public double AriesMerPassDisplay { get; internal set; }

        /// <summary>Per-body columns.</summary>
        public readonly DailyPageBody Sun, Moon, Venus, Mars, Jupiter, Saturn;

        /// <summary>
        /// Equation of time at 0h and 12h UT, minutes of time: apparent minus mean solar time (positive when the Sun
        /// transits before 12h; the Almanac prints the magnitude, shading negative values). Display values are
        /// rounded to the second, in minutes, unsigned.
        /// </summary>
        public double EquationOfTime00hMin { get; internal set; }
        public double EquationOfTime12hMin { get; internal set; }
        public double EquationOfTime00hDisplay { get; internal set; }
        public double EquationOfTime12hDisplay { get; internal set; }

        /// <summary>
        /// Moon's upper (GHA 0°) and lower (GHA 180°) Greenwich meridian passages on this day, UT hours; NaN when
        /// there is none on this day. Display values are rounded to the minute.
        /// </summary>
        public double MoonMerPassUpperHours { get; internal set; }
        public double MoonMerPassLowerHours { get; internal set; }
        public double MoonMerPassUpperDisplay { get; internal set; }
        public double MoonMerPassLowerDisplay { get; internal set; }

        /// <summary>
        /// STAR EXTENSION POINT. SHA and Dec of Polaris (0) and the 57 navigational stars (1..57), degrees, and as
        /// printed. NaN until a `partial void FillStars()` implementation (in a separate partial file, using
        /// Almanac.Star) fills them; this file does not compute stars.
        /// </summary>
        public readonly double[] StarSha = new double[StarCount], StarDec = new double[StarCount],
            StarShaDisplay = new double[StarCount], StarDecDisplay = new double[StarCount];

        DailyPage(int year, int month, int day)
        {
            Year = year; Month = month; Day = day;
            Ut0 = UtTime.FromCalendar(year, month, day, 0, 0, 0.0);
            Sun = new DailyPageBody(NavBody.Sun);
            Moon = new DailyPageBody(NavBody.Moon);
            Venus = new DailyPageBody(NavBody.Venus);
            Mars = new DailyPageBody(NavBody.Mars);
            Jupiter = new DailyPageBody(NavBody.Jupiter);
            Saturn = new DailyPageBody(NavBody.Saturn);
            for (int i = 0; i < StarCount; i++)
                StarSha[i] = StarDec[i] = StarShaDisplay[i] = StarDecDisplay[i] = double.NaN;
        }

        /// <summary>The column for a body.</summary>
        public DailyPageBody Body(NavBody body)
        {
            switch (body)
            {
                case NavBody.Sun: return Sun;
                case NavBody.Moon: return Moon;
                case NavBody.Venus: return Venus;
                case NavBody.Mars: return Mars;
                case NavBody.Jupiter: return Jupiter;
                case NavBody.Saturn: return Saturn;
                default: throw new ArgumentOutOfRangeException(nameof(body));
            }
        }

        /// <summary>Computes the page for a UT calendar date.</summary>
        public static DailyPage Compute(int year, int month, int day)
        {
            var page = new DailyPage(year, month, day);
            double hour = 1.0 / 24.0;

            double[] ghaAries25 = new double[Hours + 1];
            for (int h = 0; h <= Hours; h++)
                ghaAries25[h] = Almanac.GhaAries(page.Ut0 + h * hour);
            for (int h = 0; h < Hours; h++)
            {
                page.GhaAries[h] = ghaAries25[h];
                page.GhaAriesDisplay[h] = AlmanacRounding.Gha(ghaAries25[h]);
            }
            page.AriesMerPassHours = Crossing(ghaAries25, 0.0, ut => Almanac.GhaAries(ut), page.Ut0);
            page.AriesMerPassDisplay = AlmanacRounding.Tenth(page.AriesMerPassHours * 60.0) / 60.0;

            for (int b = 0; b < 6; b++)
                page.FillBody(page.Body((NavBody)b));

            DailyPageBody sun = page.Sun;
            page.EquationOfTime00hMin = EquationOfTimeMin(sun.Gha[0], 0.0);
            page.EquationOfTime12hMin = EquationOfTimeMin(sun.Gha[12], 12.0);
            page.EquationOfTime00hDisplay = Math.Abs(AlmanacRounding.Round(page.EquationOfTime00hMin * 60.0, 1.0)) / 60.0;
            page.EquationOfTime12hDisplay = Math.Abs(AlmanacRounding.Round(page.EquationOfTime12hMin * 60.0, 1.0)) / 60.0;

            DailyPageBody moon = page.Moon;
            page.MoonMerPassUpperHours = moon.MerPassHours;
            page.MoonMerPassUpperDisplay = moon.MerPassDisplay;
            page.MoonMerPassLowerHours = Crossing(moon.Gha25, 180.0, ut => Almanac.Body(NavBody.Moon, ut).Gha, page.Ut0);
            page.MoonMerPassLowerDisplay = AlmanacRounding.Round(page.MoonMerPassLowerHours * 60.0, 1.0) / 60.0;

            page.FillStars();
            return page;
        }

        /// <summary>STAR EXTENSION POINT: implement in a separate partial file to fill StarSha/StarDec (and Display).</summary>
        partial void FillStars();

        void FillBody(DailyPageBody col)
        {
            NavBody body = col.Body;
            double hour = 1.0 / 24.0;
            double adopted = body == NavBody.Moon ? MoonAdoptedRateDeg : SunPlanetAdoptedRateDeg;

            double[] dec25 = new double[Hours + 1];
            for (int h = 0; h <= Hours; h++)
            {
                BodyAlmanac a = Almanac.Body(body, Ut0 + h * hour);
                col.Gha25[h] = a.Gha;
                dec25[h] = a.Dec;
                if (h == Hours) break;
                col.Gha[h] = a.Gha;
                col.Dec[h] = a.Dec;
                col.HpArcmin[h] = a.HpArcmin;
                col.GhaDisplay[h] = AlmanacRounding.Gha(a.Gha);
                col.DecDisplay[h] = AlmanacRounding.Dec(a.Dec);
                col.HpDisplay[h] = AlmanacRounding.Tenth(a.HpArcmin);
                if (h == 0) col.Sha = a.Sha;
            }
            for (int h = 0; h < Hours; h++)
            {
                col.VArcmin[h] = Angles.DegToArcmin(Angles.Norm180(col.Gha25[h + 1] - col.Gha25[h] - adopted));
                col.DArcmin[h] = Angles.DegToArcmin(dec25[h + 1] - dec25[h]);
                col.VDisplay[h] = AlmanacRounding.Tenth(col.VArcmin[h]);
                col.DDisplay[h] = Math.Abs(AlmanacRounding.Tenth(col.DArcmin[h]));
            }

            // Three-day means centred on this day (0h of the previous day to 0h of the day after next: 72 h).
            BodyAlmanac start = Almanac.Body(body, Ut0 - 1.0), end = Almanac.Body(body, Ut0 + 2.0);
            col.MeanVArcmin = Angles.DegToArcmin(Angles.Norm180(end.Gha - start.Gha - 72.0 * adopted)) / 72.0;
            col.MeanDArcmin = Angles.DegToArcmin(end.Dec - start.Dec) / 72.0;
            col.MeanVDisplay = AlmanacRounding.Tenth(col.MeanVArcmin);
            col.MeanDDisplay = Math.Abs(AlmanacRounding.Tenth(col.MeanDArcmin));

            BodyAlmanac noon = Almanac.Body(body, Ut0 + 0.5);
            col.SdArcmin = noon.SdArcmin;
            col.SdDisplay = AlmanacRounding.Tenth(noon.SdArcmin);
            col.Magnitude = noon.Magnitude;
            col.MagnitudeDisplay = AlmanacRounding.Tenth(noon.Magnitude);
            col.ShaDisplay = AlmanacRounding.Gha(col.Sha);

            col.MerPassHours = Crossing(col.Gha25, 0.0, ut => Almanac.Body(body, ut).Gha, Ut0);
            col.MerPassDisplay = AlmanacRounding.Round(col.MerPassHours * 60.0, 1.0) / 60.0;
        }

        /// <summary>Equation of time, minutes of time, from the Sun's GHA at a UT hour: GHA − (15° × hour + 180°).</summary>
        static double EquationOfTimeMin(double sunGha, double utHour) =>
            Angles.Norm180(sunGha - (15.0 * utHour + 180.0)) * 4.0;

        /// <summary>
        /// UT hours in [0, 24) at which an hour angle increasing through the day passes `target` (degrees),
        /// bracketed from the 25 hourly values and refined by the secant method; NaN if it does not on this day.
        /// </summary>
        static double Crossing(double[] gha25, double target, Func<double, double> ghaAt, double ut0)
        {
            for (int h = 0; h < Hours; h++)
            {
                double a = Angles.Norm180(gha25[h] - target), b = Angles.Norm180(gha25[h + 1] - target);
                if (!(a < 0.0 && b >= 0.0)) continue;
                double t0 = h, f0 = a, t1 = h + 1, f1 = b;
                for (int i = 0; i < 6; i++)
                {
                    double t = t0 - f0 * (t1 - t0) / (f1 - f0);
                    double f = Angles.Norm180(ghaAt(ut0 + t / 24.0) - target);
                    t0 = t1; f0 = f1; t1 = t; f1 = f;
                    if (Math.Abs(f) < 1e-7) break;
                }
                return t1 >= 0.0 && t1 < Hours ? t1 : double.NaN;
            }
            return double.NaN;
        }
    }

    /// <summary>One body's column on a daily page. Angles in degrees; v, d, HP, SD in arcminutes.</summary>
    public sealed class DailyPageBody
    {
        /// <summary>The body.</summary>
        public readonly NavBody Body;

        /// <summary>Hourly GHA and Dec at 0h..23h UT, degrees; and as printed (degrees rounded to 0.1′).</summary>
        public readonly double[] Gha = new double[DailyPage.Hours], Dec = new double[DailyPage.Hours],
            GhaDisplay = new double[DailyPage.Hours], DecDisplay = new double[DailyPage.Hours];

        /// <summary>Hourly v (signed: excess of GHA change from this hour to the next over the adopted rate) and d
        /// (signed Dec change to the next hour), arcmin. The Almanac prints these for the Moon; display d is unsigned.</summary>
        public readonly double[] VArcmin = new double[DailyPage.Hours], DArcmin = new double[DailyPage.Hours],
            VDisplay = new double[DailyPage.Hours], DDisplay = new double[DailyPage.Hours];

        /// <summary>Hourly horizontal parallax, arcmin (printed for the Moon).</summary>
        public readonly double[] HpArcmin = new double[DailyPage.Hours], HpDisplay = new double[DailyPage.Hours];

        /// <summary>Mean hourly v and d over the three days centred on the page date, arcmin (printed for the Sun's d
        /// and the planets' v and d); display d is unsigned.</summary>
        public double MeanVArcmin { get; internal set; }
        public double MeanDArcmin { get; internal set; }
        public double MeanVDisplay { get; internal set; }
        public double MeanDDisplay { get; internal set; }

        /// <summary>Semi-diameter at 12h UT, arcmin.</summary>
        public double SdArcmin { get; internal set; }
        public double SdDisplay { get; internal set; }

        /// <summary>Visual magnitude at 12h UT.</summary>
        public double Magnitude { get; internal set; }
        public double MagnitudeDisplay { get; internal set; }

        /// <summary>SHA at 0h UT (360° − RA), degrees (printed for the planets).</summary>
        public double Sha { get; internal set; }
        public double ShaDisplay { get; internal set; }

        /// <summary>Upper Greenwich meridian passage on this day, UT hours (NaN if none); display rounded to the minute.</summary>
        public double MerPassHours { get; internal set; }
        public double MerPassDisplay { get; internal set; }

        internal readonly double[] Gha25 = new double[DailyPage.Hours + 1];

        internal DailyPageBody(NavBody body) { Body = body; }
    }
}
