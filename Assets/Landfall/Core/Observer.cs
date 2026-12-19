namespace Landfall.Core
{
    /// <summary>
    /// An observer on the Earth: geodetic latitude and east longitude on the WGS 84 ellipsoid, eye height above the
    /// sea (taken as height above the ellipsoid; the geoid undulation is ignored), and the air temperature and pressure
    /// used for refraction.
    /// </summary>
    public readonly struct Observer
    {
        /// <summary>Geodetic latitude, degrees, north positive.</summary>
        public readonly double LatDeg;

        /// <summary>Longitude, degrees, east positive.</summary>
        public readonly double LonDeg;

        /// <summary>Height of eye above the sea, metres.</summary>
        public readonly double HeightOfEyeM;

        /// <summary>Air temperature, degrees Celsius.</summary>
        public readonly double TemperatureC;

        /// <summary>Air pressure, hPa (= mb).</summary>
        public readonly double PressureHpa;

        /// <summary>Creates an observer from all its fields.</summary>
        public Observer(double latDeg, double lonDeg, double heightOfEyeM, double temperatureC, double pressureHpa)
        {
            LatDeg = latDeg;
            LonDeg = lonDeg;
            HeightOfEyeM = heightOfEyeM;
            TemperatureC = temperatureC;
            PressureHpa = pressureHpa;
        }

        /// <summary>An observer in the Almanac's standard atmosphere (10 °C, 1010 hPa).</summary>
        public static Observer Standard(double latDeg, double lonDeg, double heightOfEyeM) =>
            new Observer(latDeg, lonDeg, heightOfEyeM, Corrections.StandardTemperatureC, Corrections.StandardPressureHpa);

        /// <summary>The same observer at another position (height and atmosphere kept).</summary>
        public Observer At(double latDeg, double lonDeg) =>
            new Observer(latDeg, lonDeg, HeightOfEyeM, TemperatureC, PressureHpa);
    }
}
