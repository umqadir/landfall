using System;

namespace Landfall.Core
{
    /// <summary>
    /// Sky visibility model for the renderer: sky luminance, naked-eye limiting magnitude and sea-horizon contrast as
    /// smooth functions of the Sun's and Moon's altitudes and the Moon's illuminated fraction. A rendering model built
    /// only from published formulas (sources listed in reference/SOURCES.tsv):
    ///
    /// 1. Illuminance of the Sun and Moon on a horizontal surface, split into direct and sky light:
    ///    USNO Circular 171 (Janiczek and DeYoung 1987), BASIC lines 1030, 1100-1110, 2200-2240 (PDF pp. 32-35):
    ///    U = sin HA, X = 753.6616, S = asin(X cos HA/(X + 1)), M = X (cos S - U) + cos S (air mass),
    ///    direct = exp(-0.21 M) U, sky = 0.0289 exp(-0.042 M) (1 + (HA + 90) U/57.29578);
    ///    Sun: 133775 lux x (direct + sky); Moon: P x (direct + sky) with
    ///    P = 0.418 [0.892 exp(-3.343/tan(E/2)^0.632) + 0.0344 (sin E - E cos E)] / (1 - 0.005 cos E - 0.03 sin Z),
    ///    E the Sun-Moon elongation (illuminated fraction k = (1 - cos E)/2, line 1170), Z the Moon's altitude.
    ///    The Circular fits Jones and Condit and Brown's measurements "from the zenith to that of nautical twilight"
    ///    (Appendix B); below -12 deg the sky term keeps falling smoothly and the night sky dominates.
    ///    Deviation: the Circular lifts the geometric altitude to apparent with a modified Bennett formula that it
    ///    switches off below -5/6 deg (line 2170), a 0.6 deg step; this model uses
    ///    <see cref="Corrections.ApparentFromTrueAltitude"/> instead, which is smooth and monotone.
    /// 2. Zenith sky luminance B (cd m^-2) = (Sun sky light x Z(sunAlt) + Moon sky light, lux)/pi + B_night.
    ///    The sky-light illuminance of a uniform sky is pi times its luminance; in daylight the model takes the zenith at
    ///    that mean (Z = 1). In twilight the zenith is much darker than the sky average (the glow sits over the Sun's
    ///    azimuth): against the measured zenith V twilight brightness of Patat et al. (2006, Table 1, Paranal) the
    ///    uniform-sky value is 1.5-1.9 mag too bright. Z is therefore a calibration constant k below Sun -5 deg, computed
    ///    in the static constructor as the geometric-mean ratio of Patat's V fit to the uniform-sky value over
    ///    zeta = 95..100 deg (the fit's twilight-dominated range), joined to Z = 1 at the horizon by a smoothstep in
    ///    altitude over 0..-5 deg (C1, monotone). This is a fitted constant, stated as such; the fit uses Paranal
    ///    (2600 m, about 30% darker in V than a low site per Patat et al.) without correcting for site.
    ///    B_night = 2e-4 cd m^-2 (21.83 mag arcsec^-2), Crumey (2014) sec. 1.1, "representative of a truly dark sky".
    ///    Surface brightness mu = -2.5 log B + 12.58 (Crumey 2014, sec. 1.1).
    /// 3. Point-source threshold: Crumey (2014) eq. 34 with the Blackwell values eq. 28 (valid from zero to full
    ///    daylight), dI = (sqrt(a1 B^1/2 + a2 B^3/4 + a3 B) + a4 B^1/4 + a5 B^1/2)^2 lux, times the field factor
    ///    F = 2 ("a notional value F = 2 (limit 6.18 mag) could be taken as a typical overall field factor", sec. 3.1);
    ///    limiting magnitude m = -2.5 log(F dI) - 13.99 (sec. 1.1). Zenith value, no extinction.
    ///    Eq. 34 with eq. 28 is not monotone: dI falls by 2.5% (0.03 mag) between B = 0.0216 and about 0.047 cd m^-2
    ///    (the scotopic branch, eqs. 32/26, peaks at the same place). The model holds dI at its local peak across that
    ///    dip (running maximum over B), so the limiting magnitude never increases as the sky brightens.
    /// 4. Horizon contrast: a logistic in log10 B anchored to the navigational statements about twilight:
    ///    Bowditch (2024 vol. II, sec. 713): stars are best observed "when the center of the Sun is between about 3 deg
    ///    and 9 deg below the celestial horizon", and "at the darker limit of nautical twilight the horizon is generally
    ///    too dark for good observations"; USNO Circular 171 (PDF p. 10): between civil and nautical twilight "the sea
    ///    horizon is clearly defined", after nautical twilight "the horizon is generally not visible".
    ///    This model's reading of those statements (a choice, stated here): contrast 0.9 at the sky luminance of
    ///    Sun -9 deg (Moon down), 0.5 at Sun -12 deg, so the horizon is usable (> 0.5) everywhere brighter than the end of
    ///    nautical twilight, including moonlit nights brighter than that.
    /// Sun and Moon altitudes are true (geometric, unrefracted) altitudes of the centres, degrees.
    /// </summary>
    public static class Visibility
    {
        /// <summary>Night-sky luminance, cd m^-2 (Crumey 2014: 2e-4, 21.83 mag arcsec^-2).</summary>
        public const double NightSkyLuminanceCdM2 = 2e-4;

        /// <summary>Overall field factor F (Crumey 2014, sec. 3.1: notional F = 2).</summary>
        public const double DefaultFieldFactor = 2.0;

        /// <summary>Solar illuminance constant of USNO Circular 171, line 1030, lux.</summary>
        public const double SunIlluminanceLux = 133775.0;

        /// <summary>Night-sky illuminance term of USNO Circular 171, line 1130, lux.</summary>
        public const double NightSkyIlluminanceLux = 0.0005;

        /// <summary>Patat et al. (2006) Table 1, V band: zenith twilight b = a0 + a1 (zeta - 95) + a2 (zeta - 95)^2, mag arcsec^-2.</summary>
        public const double PatatVa0 = 11.84, PatatVa1 = 1.518, PatatVa2 = -0.057;

        /// <summary>Zenith-to-uniform-sky ratio k below Sun -5 deg, fitted to Patat's V fit (see the class summary).</summary>
        public static readonly double TwilightZenithFactor;

        static readonly double DipStartB, DipEndB, DipThreshold; // flat part of the monotone threshold envelope

        static readonly double HorizonLogMid;   // log10 B at Sun -12 deg, Moon down: contrast 0.5
        static readonly double HorizonLogScale; // so that contrast = 0.9 at Sun -9 deg

        static Visibility()
        {
            // Local peak of eq. 34 (golden section on log B in [0.005, 0.045]) and where it is regained (bisection).
            double lo = Math.Log(0.005), hi = Math.Log(0.045), g = (Math.Sqrt(5.0) - 1.0) / 2.0;
            for (int i = 0; i < 200; i++)
            {
                double c = hi - g * (hi - lo), d = lo + g * (hi - lo);
                if (RawThreshold(Math.Exp(c)) > RawThreshold(Math.Exp(d))) hi = d; else lo = c;
            }
            DipStartB = Math.Exp(0.5 * (lo + hi));
            DipThreshold = RawThreshold(DipStartB);
            double a = 0.05, b = 1.0;
            for (int i = 0; i < 200; i++)
            {
                double m = 0.5 * (a + b);
                if (RawThreshold(m) < DipThreshold) a = m; else b = m;
            }
            DipEndB = 0.5 * (a + b);

            double sumLog = 0.0;
            int n = 0;
            for (double zeta = 95.0; zeta <= 100.0 + 1e-9; zeta += 0.5)
            {
                double x = zeta - 95.0;
                double patatB = Math.Pow(10.0, (12.58 - (PatatVa0 + PatatVa1 * x + PatatVa2 * x * x)) / 2.5);
                UsnoFactors(90.0 - zeta, out _, out double ss);
                sumLog += Math.Log10(patatB / (SunIlluminanceLux * ss / Math.PI));
                n++;
            }
            TwilightZenithFactor = Math.Pow(10.0, sumLog / n);
            double l12 = Math.Log10(SkyLuminanceCdM2(-12.0, -90.0, 0.0));
            double l9 = Math.Log10(SkyLuminanceCdM2(-9.0, -90.0, 0.0));
            HorizonLogMid = l12;
            HorizonLogScale = (l9 - l12) / Math.Log(9.0);
        }

        /// <summary>USNO Circular 171 air-mass model: direct and sky-light factors at a geometric altitude.</summary>
        static void UsnoFactors(double trueAltDeg, out double direct, out double sky)
        {
            double ha = Corrections.ApparentFromTrueAltitude(trueAltDeg);
            if (ha > 90.0) ha = 90.0;
            if (ha < -90.0) ha = -90.0;
            double u = Angles.Sind(ha);
            const double x = 753.6616;
            double s = Math.Asin(x * Angles.Cosd(ha) / (x + 1.0));
            double cs = Math.Cos(s);
            double m = x * (cs - u) + cs;
            direct = u > 0.0 ? Math.Exp(-0.21 * m) * u : 0.0;
            sky = 0.0289 * Math.Exp(-0.042 * m) * (1.0 + (ha + 90.0) * u / 57.29578);
        }

        /// <summary>Moon brightness factor P of USNO Circular 171, lines 1100-1110, from the illuminated fraction.</summary>
        static double MoonFactor(double moonAltDeg, double illuminatedFraction)
        {
            if (illuminatedFraction <= 0.0) return 0.0;
            if (illuminatedFraction > 1.0) illuminatedFraction = 1.0;
            double e = Math.Acos(1.0 - 2.0 * illuminatedFraction);
            double p = 0.892 * Math.Exp(-3.343 / Math.Pow(Math.Tan(e / 2.0), 0.632))
                       + 0.0344 * (Math.Sin(e) - e * Math.Cos(e));
            return 0.418 * p / (1.0 - 0.005 * Math.Cos(e) - 0.03 * Angles.Sind(moonAltDeg));
        }

        /// <summary>Z(sunAlt): 1 at and above the horizon, TwilightZenithFactor at and below -5 deg, smoothstep between.</summary>
        static double ZenithFactor(double sunAltDeg)
        {
            if (sunAltDeg >= 0.0) return 1.0;
            if (sunAltDeg <= -5.0) return TwilightZenithFactor;
            double u = (sunAltDeg + 5.0) / 5.0; // 0 at -5, 1 at 0
            double w = u * u * (3.0 - 2.0 * u);
            return TwilightZenithFactor + (1.0 - TwilightZenithFactor) * w;
        }

        /// <summary>Total horizontal illuminance, lux (Sun + Moon + night sky), USNO Circular 171 for a clear sky.</summary>
        public static double HorizontalIlluminanceLux(double sunAltDeg, double moonAltDeg, double moonIlluminatedFraction)
        {
            UsnoFactors(sunAltDeg, out double sd, out double ss);
            UsnoFactors(moonAltDeg, out double md, out double ms);
            return SunIlluminanceLux * (sd + ss) + MoonFactor(moonAltDeg, moonIlluminatedFraction) * (md + ms)
                   + NightSkyIlluminanceLux;
        }

        /// <summary>Sky luminance, cd m^-2: (sky light of Sun and Moon)/pi + night sky.</summary>
        public static double SkyLuminanceCdM2(double sunAltDeg, double moonAltDeg, double moonIlluminatedFraction)
        {
            UsnoFactors(sunAltDeg, out _, out double ss);
            UsnoFactors(moonAltDeg, out _, out double ms);
            double skyLux = SunIlluminanceLux * ss * ZenithFactor(sunAltDeg) + MoonFactor(moonAltDeg, moonIlluminatedFraction) * ms;
            if (skyLux < 0.0) skyLux = 0.0;
            return skyLux / Math.PI + NightSkyLuminanceCdM2;
        }

        /// <summary>Sky surface brightness, V mag arcsec^-2: -2.5 log B + 12.58 (Crumey 2014).</summary>
        public static double SkyBrightnessMagArcsec2(double sunAltDeg, double moonAltDeg, double moonIlluminatedFraction) =>
            LuminanceToMagArcsec2(SkyLuminanceCdM2(sunAltDeg, moonAltDeg, moonIlluminatedFraction));

        /// <summary>cd m^-2 to mag arcsec^-2 (Crumey 2014, sec. 1.1).</summary>
        public static double LuminanceToMagArcsec2(double bCdM2) => -2.5 * Math.Log10(bCdM2) + 12.58;

        /// <summary>
        /// Naked-eye point-source threshold illuminance, lux, against background luminance B (cd m^-2):
        /// Crumey (2014) eq. 34 with eq. 28, without the field factor, held flat across its 2.5% dip between
        /// B = 0.0216 and 0.047 cd m^-2 so that it never decreases with B.
        /// </summary>
        public static double ThresholdIlluminanceLux(double bCdM2) =>
            bCdM2 > DipStartB && bCdM2 < DipEndB ? DipThreshold : RawThreshold(bCdM2);

        /// <summary>Crumey (2014) eq. 34 with eq. 28, as printed.</summary>
        static double RawThreshold(double bCdM2)
        {
            const double a1 = 5.949e-8, a2 = -2.389e-7, a3 = 2.459e-7, a4 = 4.120e-4, a5 = -4.225e-4;
            double b2 = Math.Sqrt(bCdM2), b4 = Math.Sqrt(b2);
            double t = Math.Sqrt(a1 * b2 + a2 * b2 * b4 + a3 * bCdM2) + a4 * b4 + a5 * b2;
            return t * t;
        }

        /// <summary>Limiting V magnitude for a background luminance: -2.5 log(F dI) - 13.99 (Crumey 2014).</summary>
        public static double LimitingMagnitudeForLuminance(double bCdM2, double fieldFactor = DefaultFieldFactor) =>
            -2.5 * Math.Log10(fieldFactor * ThresholdIlluminanceLux(bCdM2)) - 13.99;

        /// <summary>Naked-eye limiting magnitude at the zenith for the given Sun and Moon (F = 2, no extinction).</summary>
        public static double LimitingMagnitude(double sunAltDeg, double moonAltDeg, double moonIlluminatedFraction) =>
            LimitingMagnitudeForLuminance(SkyLuminanceCdM2(sunAltDeg, moonAltDeg, moonIlluminatedFraction));

        /// <summary>
        /// Sea-horizon contrast in [0, 1]: 1 / (1 + exp(-(log10 B - log10 B(-12)) / s)), with s set so the value is 0.9 at
        /// Sun -9 deg and 0.5 at Sun -12 deg (Moon down). Smooth and increasing with sky luminance, hence with Sun and Moon
        /// altitude and Moon phase.
        /// </summary>
        public static double HorizonContrast(double sunAltDeg, double moonAltDeg, double moonIlluminatedFraction)
        {
            double l = Math.Log10(SkyLuminanceCdM2(sunAltDeg, moonAltDeg, moonIlluminatedFraction));
            return 1.0 / (1.0 + Math.Exp(-(l - HorizonLogMid) / HorizonLogScale));
        }
    }
}
