namespace Landfall.Core
{
    /// <summary>
    /// Almanac quantities of a Sun/Moon/planet at one instant: geocentric apparent place referred to the
    /// true equator and equinox of date, as tabulated in the Nautical Almanac.
    /// </summary>
    public readonly struct BodyAlmanac
    {
        /// <summary>Greenwich hour angle, degrees in [0, 360).</summary>
        public readonly double Gha;

        /// <summary>Declination, degrees, north positive.</summary>
        public readonly double Dec;

        /// <summary>Sidereal hour angle = 360° − apparent right ascension, degrees in [0, 360).</summary>
        public readonly double Sha;

        /// <summary>Geocentric semi-diameter, arcminutes.</summary>
        public readonly double SdArcmin;

        /// <summary>Equatorial horizontal parallax, arcminutes (sin HP = 6378.137 km / distance).</summary>
        public readonly double HpArcmin;

        /// <summary>Apparent visual magnitude.</summary>
        public readonly double Magnitude;

        /// <summary>Geocentric distance (light-time aberrated), au.</summary>
        public readonly double DistanceAu;

        /// <summary>Creates a value from its parts.</summary>
        public BodyAlmanac(double gha, double dec, double sha, double sdArcmin, double hpArcmin, double magnitude, double distanceAu)
        {
            Gha = gha;
            Dec = dec;
            Sha = sha;
            SdArcmin = sdArcmin;
            HpArcmin = hpArcmin;
            Magnitude = magnitude;
            DistanceAu = distanceAu;
        }
    }
}
