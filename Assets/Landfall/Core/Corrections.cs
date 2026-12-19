using System;

namespace Landfall.Core
{
    /// <summary>
    /// Sextant altitude corrections, using the formulae printed in The Nautical Almanac 2019,
    /// "Sight Reduction Procedures", section 8, steps 1-6 (pp. 280-281).
    /// All functions are static and allocation-free.
    /// Units: altitudes in degrees, corrections in arcminutes.
    /// </summary>
    public static class Corrections
    {
        /// <summary>Standard temperature of the Almanac's mean refraction, deg C (procedures step 3).</summary>
        public const double StandardTemperatureC = 10.0;

        /// <summary>Standard pressure of the Almanac's mean refraction, hPa = mb (procedures step 3).</summary>
        public const double StandardPressureHpa = 1010.0;

        /// <summary>Sun horizontal parallax, arcminutes: "For the Sun HP = 0.0024 deg" (procedures step 4).</summary>
        public const double SunHpArcmin = 0.0024 * 60.0;

        /// <summary>Moon semi-diameter per unit HP: "SD = 0.2724 HP" (procedures step 5).</summary>
        public const double MoonSdPerHp = 0.2724;

        /// <summary>
        /// Apparent altitude below which the printed R0 formula is replaced by a smooth continuation, degrees.
        /// The printed R0 = 0.0167 deg / tan(H + 7.32/(H + 4.32)) has its maximum at H = -1.6145 deg and a pole at
        /// H = -4.32 deg, so it cannot be used for the whole sky. Down to this altitude it is used exactly as printed
        /// (it is smooth and strictly decreasing there); below it, R0 continues as
        /// R0(H) = R0(Hj) + s tau (1 - exp((H - Hj)/tau)), s = -dR0/dH at Hj, tau = 1 deg:
        /// value and slope match at the join (C1), R0 keeps increasing as H decreases, and tends to the finite
        /// limit R0(Hj) + s tau (about 60.9') far below the horizon. Physically, apparent altitudes below
        /// about -0.1 deg cannot be seen from a ship's deck (they lie beyond the sea horizon), so this branch
        /// only keeps the renderer's below-horizon geometry finite, monotone and invertible.
        /// </summary>
        public const double RefractionJoinAltDeg = -1.0;

        const double JoinTauDeg = 1.0;
        const double R0CoefArcmin = 0.0167 * 60.0; // printed 0.0167 deg
        const double DegPerRad = 180.0 / Math.PI;

        // ------------------------------------------------------------------ step 1: dip

        /// <summary>
        /// Dip of the sea horizon, arcminutes (positive), procedures step 1: D = 0.0293 deg sqrt(h), h in metres.
        /// (The Explanation, sec. 16, prints the same law rounded as 1.76' sqrt(h); 0.0293 deg = 1.758'. The two differ by
        /// less than 0.02' for h below 100 m; the procedures coefficient is used because Reduce follows the procedures.)
        /// Negative heights are treated as zero.
        /// </summary>
        public static double DipArcmin(double heightOfEyeM) =>
            heightOfEyeM > 0.0 ? 0.0293 * 60.0 * Math.Sqrt(heightOfEyeM) : 0.0;

        // ------------------------------------------------------------------ step 3: refraction

        /// <summary>
        /// Refraction factor f = 0.28 P / (T + 273), P in mb, T in deg C, exactly as printed (procedures step 3).
        /// Note the printed formula gives f = 0.99929 (not 1) at the standard 10 C / 1010 mb. P = 0 gives f = 0 ("no air").
        /// </summary>
        public static double RefractionFactor(double tempC, double pressureHpa) => 0.28 * pressureHpa / (tempC + 273.0);

        /// <summary>
        /// Mean refraction R0 at 10 C / 1010 mb, arcminutes, as a function of APPARENT altitude:
        /// R0 = 0.0167 deg / tan(H + 7.32/(H + 4.32)) (procedures step 3) for H >= -1 deg, the documented smooth
        /// continuation below (see <see cref="RefractionJoinAltDeg"/>). Strictly decreasing in H everywhere; slightly
        /// negative (down to -0.0014') above H = 89.92 deg, as the printed formula is.
        /// </summary>
        public static double RefractionR0Arcmin(double apparentAltDeg)
        {
            R0AndSlope(apparentAltDeg, out double r, out _);
            return r;
        }

        /// <summary>
        /// Refraction R = f R0 (procedures step 3), arcminutes, positive, as a function of apparent altitude.
        /// At the default (standard) arguments this is 0.99929 R0 because of the printed f; use
        /// <see cref="RefractionR0Arcmin"/> for R0 itself (the procedures' "otherwise set R = R0").
        /// </summary>
        public static double RefractionArcmin(double apparentAltDeg, double tempC = StandardTemperatureC,
                                              double pressureHpa = StandardPressureHpa) =>
            RefractionFactor(tempC, pressureHpa) * RefractionR0Arcmin(apparentAltDeg);

        /// <summary>
        /// Bennett's improved refraction (formula H; Bennett 1982, J. Navigation 35, 255, as reproduced in Meeus,
        /// Astronomical Algorithms ch. 16; sources in reference/SOURCES.tsv), arcminutes, from apparent altitude H:
        /// R' = cot(H + 7.31/(H + 4.4)), R = R' - 0.06 sin(14.7 R' + 13) (sine argument in degrees), times the published
        /// scaling (P/1010)(283/(273 + T)) for the reference conditions 1010 mb, 10 C. The Almanac's f = 0.28 P/(T + 273) is
        /// the same law with 283/1010 rounded to 0.28. Published range 0-90 deg; no below-horizon continuation (pole at
        /// H = -4.4 deg). Not the default model: against the Almanac 2019 tables it is inside 0.1' on A2 (10-90 deg) but up
        /// to 0.66' off A3 below about 3 deg, where the printed procedures formula is the better match (see CorrectionsTests).
        /// </summary>
        public static double RefractionBennettArcmin(double apparentAltDeg, double tempC = StandardTemperatureC,
                                                     double pressureHpa = StandardPressureHpa)
        {
            double r1 = 1.0 / Angles.Tand(apparentAltDeg + 7.31 / (apparentAltDeg + 4.4));
            double r = r1 - 0.06 * Angles.Sind(14.7 * r1 + 13.0);
            return pressureHpa / 1010.0 * (283.0 / (273.0 + tempC)) * r;
        }

        /// <summary>True (unrefracted) altitude from apparent altitude: H - f R0(H)/60, degrees.</summary>
        public static double TrueFromApparentAltitude(double apparentAltDeg, double tempC = StandardTemperatureC,
                                                      double pressureHpa = StandardPressureHpa) =>
            apparentAltDeg - RefractionArcmin(apparentAltDeg, tempC, pressureHpa) / 60.0;

        /// <summary>
        /// Inverse of <see cref="TrueFromApparentAltitude"/>: the apparent altitude Ha with Ha - f R0(Ha)/60 = true.
        /// Newton iteration on g(H) = H - f R0(H)/60 - true (g' >= 1 everywhere), started from
        /// H0 = true + f R0(true)/60, which lies above the root because R0 decreases with H. Converges to
        /// |dH| below 1e-12 deg in at most a few steps; capped at 8. No allocation.
        /// </summary>
        public static double ApparentFromTrueAltitude(double trueAltDeg, double tempC = StandardTemperatureC,
                                                      double pressureHpa = StandardPressureHpa)
        {
            double f = RefractionFactor(tempC, pressureHpa);
            R0AndSlope(trueAltDeg, out double r0, out _);
            double h = trueAltDeg + f * r0 / 60.0;
            for (int i = 0; i < 8; i++)
            {
                R0AndSlope(h, out r0, out double slope);
                double g = h - f * r0 / 60.0 - trueAltDeg;
                double dg = 1.0 - f * slope / 60.0;
                double step = g / dg;
                h -= step;
                if (Math.Abs(step) < 1e-12) break;
            }
            return h;
        }

        /// <summary>R0 (arcmin) and dR0/dH (arcmin per degree) at apparent altitude H.</summary>
        static void R0AndSlope(double h, out double r0, out double slope)
        {
            if (h >= RefractionJoinAltDeg)
            {
                PrintedR0(h, out r0, out slope);
                return;
            }
            PrintedR0(RefractionJoinAltDeg, out double rj, out double sj); // sj < 0
            double e = Math.Exp((h - RefractionJoinAltDeg) / JoinTauDeg);
            r0 = rj - sj * JoinTauDeg * (1.0 - e);
            slope = sj * e;
        }

        static void PrintedR0(double h, out double r0, out double slope)
        {
            double d = h + 4.32;
            double aDeg = h + 7.32 / d;
            double a = aDeg / DegPerRad;
            double s = Math.Sin(a), c = Math.Cos(a);
            r0 = R0CoefArcmin * c / s;
            double daDh = 1.0 - 7.32 / (d * d);
            slope = -R0CoefArcmin / (s * s) * daDh / DegPerRad;
        }

        // ------------------------------------------------------------------ renderer table

        /// <summary>Recommended LUT range start: true altitude, degrees.</summary>
        public const double LutDefaultMinTrueAltDeg = -5.0;

        /// <summary>Recommended LUT range end: true altitude, degrees.</summary>
        public const double LutDefaultMaxTrueAltDeg = 90.0;

        /// <summary>Recommended LUT size (entries). Linear interpolation of the default table is within 0.0076' of the exact lift (worst at the C1 join, true -1.89 deg; 0.0032' above true 0 deg), asserted under 0.01' in RefractionInverseTests.</summary>
        public const int LutDefaultSize = 1024;

        /// <summary>
        /// Fills lut with the refraction lift, degrees (apparent - true), at uniformly spaced TRUE altitudes:
        /// lut[i] is the lift at t_i = min + i (max - min)/(n - 1), i = 0..n-1 (first and last entries sit exactly on
        /// min and max). The shader maps a true altitude t to u = (t - min)/(max - min), samples linearly at
        /// texel centre u (n - 1) and adds the lift. Recommended: [-5, 90] deg, 1024 entries.
        /// </summary>
        public static void FillRefractionLut(float[] lut, double minTrueAltDeg, double maxTrueAltDeg,
                                             double tempC, double pressureHpa)
        {
            int n = lut.Length;
            if (n == 0) return;
            double step = n > 1 ? (maxTrueAltDeg - minTrueAltDeg) / (n - 1) : 0.0;
            for (int i = 0; i < n; i++)
            {
                double t = minTrueAltDeg + i * step;
                lut[i] = (float)(ApparentFromTrueAltitude(t, tempC, pressureHpa) - t);
            }
        }

        // ------------------------------------------------------------------ steps 4 and 5: parallax and semi-diameter

        /// <summary>Parallax in altitude PA = HP cos H, arcminutes (procedures step 4; Sun, Venus, Mars).</summary>
        public static double ParallaxInAltitudeArcmin(double hpArcmin, double apparentAltDeg) =>
            hpArcmin * Angles.Cosd(apparentAltDeg);

        /// <summary>
        /// Moon parallax in altitude with the oblateness term, arcminutes: PA = HP cos H + OB (procedures step 4).
        /// </summary>
        public static double MoonParallaxInAltitudeArcmin(double hpArcmin, double apparentAltDeg, double latDeg,
                                                          double azimuthDeg) =>
            ParallaxInAltitudeArcmin(hpArcmin, apparentAltDeg) + MoonOblatenessArcmin(apparentAltDeg, latDeg, azimuthDeg);

        /// <summary>
        /// Oblateness correction OB = -0.0032 deg sin^2 Lat cos H + 0.0032 deg sin(2 Lat) cos Z sin H, arcminutes
        /// (procedures step 4; Z is the Moon's true azimuth).
        /// </summary>
        public static double MoonOblatenessArcmin(double apparentAltDeg, double latDeg, double azimuthDeg)
        {
            double sl = Angles.Sind(latDeg);
            return 0.0032 * 60.0 * (-sl * sl * Angles.Cosd(apparentAltDeg)
                                    + Angles.Sind(2.0 * latDeg) * Angles.Cosd(azimuthDeg) * Angles.Sind(apparentAltDeg));
        }

        /// <summary>
        /// The printed mid-latitude approximation OB = -0.0017 deg cos H, arcminutes (procedures step 4: "At mid-latitudes
        /// and for altitudes of the Moon below 60 deg"). Not used by Reduce, which uses the full OB.
        /// </summary>
        public static double MoonOblatenessApproxArcmin(double apparentAltDeg) => -0.0017 * 60.0 * Angles.Cosd(apparentAltDeg);

        /// <summary>Moon semi-diameter SD = 0.2724 HP, arcminutes (procedures step 5).</summary>
        public static double MoonSemiDiameterArcmin(double hpArcmin) => MoonSdPerHp * hpArcmin;

        // ------------------------------------------------------------------ the whole chain

        /// <summary>
        /// Reduces a sextant altitude to observed altitude following procedures section 8, steps 1-6, in order:
        /// 1 D = 0.0293 deg sqrt(h); 2 H = Hs + I - D (I = -IE); 3 R = f R0(H); 4 PA = HP cos H (+ OB for the Moon);
        /// 5 SD as given; 6 Ho = H - R + PA +/- SD (+ lower limb, - upper limb).
        /// </summary>
        public static SightBreakdown Reduce(in SextantSight s)
        {
            double dip = DipArcmin(s.HeightOfEyeM);
            double ic = -s.IndexErrorArcmin;
            double ha = s.Hs + (ic - dip) / 60.0;
            double f = RefractionFactor(s.TemperatureC, s.PressureHpa);
            double r = f * RefractionR0Arcmin(ha);
            double pa = Parallax(s, ha);
            double sd = SdTerm(s);
            double ho = ha + (-r + pa + sd) / 60.0;
            return new SightBreakdown(s.Hs, ic, -dip, ha, -r, f, pa, sd, ho);
        }

        /// <summary>
        /// The sextant altitude a perfect observer would read for a body whose observed (geocentric, centre)
        /// altitude is hoDeg, with the instrument, eye height, atmosphere, limb, HP and SD of s (s.Hs is ignored).
        /// Exact inverse of <see cref="Reduce"/>: Reduce(s.WithHs(SimulateHs(s, ho))).Ho == ho to about 1e-9 deg.
        /// For a topocentric altitude (parallax already applied) pass a sight with HpArcmin = 0.
        /// </summary>
        public static double SimulateHs(in SextantSight s, double hoDeg)
        {
            double f = RefractionFactor(s.TemperatureC, s.PressureHpa);
            double sd = SdTerm(s);
            double target = hoDeg - sd / 60.0;
            // Start from the apparent altitude of a body without parallax, then Newton on
            // g(H) = H - f R0(H)/60 + PA(H)/60 - target.
            double h = ApparentFromTrueAltitude(target - Parallax(s, target) / 60.0, s.TemperatureC, s.PressureHpa);
            for (int i = 0; i < 8; i++)
            {
                R0AndSlope(h, out double r0, out double r0Slope);
                double g = h + (-f * r0 + Parallax(s, h)) / 60.0 - target;
                double dg = 1.0 + (-f * r0Slope + ParallaxSlope(s, h)) / 60.0;
                double step = g / dg;
                h -= step;
                if (Math.Abs(step) < 1e-12) break;
            }
            double dip = DipArcmin(s.HeightOfEyeM);
            return h + (dip + s.IndexErrorArcmin) / 60.0;
        }

        static double Parallax(in SextantSight s, double ha) =>
            s.IsMoon
                ? MoonParallaxInAltitudeArcmin(s.HpArcmin, ha, s.LatDeg, s.AzimuthDeg)
                : ParallaxInAltitudeArcmin(s.HpArcmin, ha);

        /// <summary>dPA/dH, arcminutes per degree.</summary>
        static double ParallaxSlope(in SextantSight s, double ha)
        {
            double d = -s.HpArcmin * Angles.Sind(ha);
            if (s.IsMoon)
            {
                double sl = Angles.Sind(s.LatDeg);
                d += 0.0032 * 60.0 * (sl * sl * Angles.Sind(ha)
                                      + Angles.Sind(2.0 * s.LatDeg) * Angles.Cosd(s.AzimuthDeg) * Angles.Cosd(ha));
            }
            return d / DegPerRad;
        }

        static double SdTerm(in SextantSight s) =>
            s.Limb == Limb.Lower ? s.SdArcmin : (s.Limb == Limb.Upper ? -s.SdArcmin : 0.0);
    }
}
