namespace Landfall.Core
{
    /// <summary>Which part of a Sun or Moon disc was brought to the horizon.</summary>
    public enum Limb
    {
        /// <summary>The centre of the body (stars, planets, or a body treated as a point).</summary>
        Center,
        /// <summary>Lower limb: semi-diameter is added.</summary>
        Lower,
        /// <summary>Upper limb: semi-diameter is subtracted.</summary>
        Upper,
    }

    /// <summary>
    /// One marine sextant observation and everything needed to reduce it to observed altitude.
    /// Index error convention: IndexErrorArcmin is the instrument's reading error,
    /// positive when the sextant reads high ("on the arc"), so Ha = Hs - IE - dip.
    /// The Nautical Almanac's procedures write H = Hs + I - D with I the "sextant index error" used as a
    /// correction; that I is the index correction (Bowditch's IC), I = -IE.
    /// </summary>
    public readonly struct SextantSight
    {
        /// <summary>Sextant altitude Hs, degrees.</summary>
        public readonly double Hs;
        /// <summary>Index error IE, arcminutes, positive when the instrument reads high (on the arc).</summary>
        public readonly double IndexErrorArcmin;
        /// <summary>Height of eye above the sea, metres.</summary>
        public readonly double HeightOfEyeM;
        /// <summary>Air temperature, degrees Celsius.</summary>
        public readonly double TemperatureC;
        /// <summary>Air pressure, hPa (= mb).</summary>
        public readonly double PressureHpa;
        /// <summary>Limb observed.</summary>
        public readonly Limb Limb;
        /// <summary>Horizontal parallax, arcminutes (0 for stars, Jupiter and Saturn).</summary>
        public readonly double HpArcmin;
        /// <summary>Semi-diameter, arcminutes, used as given (Sun: from the daily page; Moon: 0.2724 HP).</summary>
        public readonly double SdArcmin;
        /// <summary>True for the Moon: the parallax in altitude then includes the oblateness term OB.</summary>
        public readonly bool IsMoon;
        /// <summary>Observer latitude, degrees north positive (used only by the Moon's OB term).</summary>
        public readonly double LatDeg;
        /// <summary>Azimuth Zn of the body, degrees (used only by the Moon's OB term).</summary>
        public readonly double AzimuthDeg;

        /// <summary>Creates a sight from all its fields.</summary>
        public SextantSight(double hs, double indexErrorArcmin, double heightOfEyeM,
                            Limb limb = Limb.Center, double hpArcmin = 0.0, double sdArcmin = 0.0,
                            double temperatureC = Corrections.StandardTemperatureC,
                            double pressureHpa = Corrections.StandardPressureHpa,
                            bool isMoon = false, double latDeg = 0.0, double azimuthDeg = 0.0)
        {
            Hs = hs;
            IndexErrorArcmin = indexErrorArcmin;
            HeightOfEyeM = heightOfEyeM;
            Limb = limb;
            HpArcmin = hpArcmin;
            SdArcmin = sdArcmin;
            TemperatureC = temperatureC;
            PressureHpa = pressureHpa;
            IsMoon = isMoon;
            LatDeg = latDeg;
            AzimuthDeg = azimuthDeg;
        }

        /// <summary>A star (no parallax, no semi-diameter).</summary>
        public static SextantSight Star(double hs, double indexErrorArcmin, double heightOfEyeM,
                                        double temperatureC = Corrections.StandardTemperatureC,
                                        double pressureHpa = Corrections.StandardPressureHpa) =>
            new SextantSight(hs, indexErrorArcmin, heightOfEyeM, Limb.Center, 0.0, 0.0, temperatureC, pressureHpa);

        /// <summary>A planet observed at its centre of light, with its HP (0 for Jupiter and Saturn).</summary>
        public static SextantSight Planet(double hs, double indexErrorArcmin, double heightOfEyeM, double hpArcmin,
                                          double temperatureC = Corrections.StandardTemperatureC,
                                          double pressureHpa = Corrections.StandardPressureHpa) =>
            new SextantSight(hs, indexErrorArcmin, heightOfEyeM, Limb.Center, hpArcmin, 0.0, temperatureC, pressureHpa);

        /// <summary>The Sun: HP = 0.0024 deg (procedures step 4), SD from the daily page.</summary>
        public static SextantSight Sun(double hs, double indexErrorArcmin, double heightOfEyeM, Limb limb, double sdArcmin,
                                       double temperatureC = Corrections.StandardTemperatureC,
                                       double pressureHpa = Corrections.StandardPressureHpa) =>
            new SextantSight(hs, indexErrorArcmin, heightOfEyeM, limb, Corrections.SunHpArcmin, sdArcmin,
                             temperatureC, pressureHpa);

        /// <summary>The Moon: SD = 0.2724 HP (procedures step 5) and the oblateness term in the parallax.</summary>
        public static SextantSight Moon(double hs, double indexErrorArcmin, double heightOfEyeM, Limb limb, double hpArcmin,
                                        double latDeg, double azimuthDeg,
                                        double temperatureC = Corrections.StandardTemperatureC,
                                        double pressureHpa = Corrections.StandardPressureHpa) =>
            new SextantSight(hs, indexErrorArcmin, heightOfEyeM, limb, hpArcmin,
                             Corrections.MoonSemiDiameterArcmin(hpArcmin), temperatureC, pressureHpa,
                             true, latDeg, azimuthDeg);

        /// <summary>The same sight with a different sextant altitude.</summary>
        public SextantSight WithHs(double hs) =>
            new SextantSight(hs, IndexErrorArcmin, HeightOfEyeM, Limb, HpArcmin, SdArcmin, TemperatureC, PressureHpa,
                             IsMoon, LatDeg, AzimuthDeg);
    }

    /// <summary>
    /// The reduction of one sight, step by step, for the sight slip. Altitudes Hs, Ha, Ho in degrees;
    /// every correction in arcminutes, signed so that
    /// Ho = Hs + (IndexCorrection + Dip + Refraction + Parallax + SemiDiameter) / 60.
    /// </summary>
    public readonly struct SightBreakdown
    {
        /// <summary>Sextant altitude, degrees.</summary>
        public readonly double Hs;
        /// <summary>Index correction = -IE (the Almanac's I), arcminutes.</summary>
        public readonly double IndexCorrectionArcmin;
        /// <summary>Dip correction = -D, arcminutes (negative).</summary>
        public readonly double DipArcmin;
        /// <summary>Apparent altitude Ha = Hs + I - D, degrees.</summary>
        public readonly double Ha;
        /// <summary>Refraction correction = -R, arcminutes (negative above the horizon).</summary>
        public readonly double RefractionArcmin;
        /// <summary>Refraction factor f = 0.28 P / (T + 273) used for R = f R0.</summary>
        public readonly double RefractionFactor;
        /// <summary>Parallax in altitude PA, arcminutes (includes OB for the Moon).</summary>
        public readonly double ParallaxArcmin;
        /// <summary>Semi-diameter correction, arcminutes: +SD lower limb, -SD upper limb, 0 centre.</summary>
        public readonly double SemiDiameterArcmin;
        /// <summary>Observed altitude Ho, degrees.</summary>
        public readonly double Ho;

        /// <summary>Creates a breakdown from its fields.</summary>
        public SightBreakdown(double hs, double indexCorrectionArcmin, double dipArcmin, double ha,
                              double refractionArcmin, double refractionFactor, double parallaxArcmin,
                              double semiDiameterArcmin, double ho)
        {
            Hs = hs;
            IndexCorrectionArcmin = indexCorrectionArcmin;
            DipArcmin = dipArcmin;
            Ha = ha;
            RefractionArcmin = refractionArcmin;
            RefractionFactor = refractionFactor;
            ParallaxArcmin = parallaxArcmin;
            SemiDiameterArcmin = semiDiameterArcmin;
            Ho = ho;
        }

        /// <summary>Sum of the signed corrections, arcminutes: Ho - Hs.</summary>
        public double TotalCorrectionArcmin =>
            IndexCorrectionArcmin + DipArcmin + RefractionArcmin + ParallaxArcmin + SemiDiameterArcmin;
    }
}
