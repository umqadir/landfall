namespace Landfall.Core
{
    /// <summary>
    /// Where a body stands in one observer's sky, and what the navigator's reduction computes for it.
    /// Degrees unless the name says otherwise.
    /// </summary>
    public readonly struct Horizontal
    {
        /// <summary>
        /// Topocentric altitude of the body's centre, unrefracted ("airless"), above the plane perpendicular to the
        /// ellipsoid normal at the observer. Parallax is applied rigorously (geocentric position minus the observer's
        /// position on the WGS 84 ellipsoid at the height of eye) and diurnal aberration is included.
        /// </summary>
        public readonly double AltTrue;

        /// <summary>AltTrue lifted by refraction for the observer's temperature and pressure (Corrections.ApparentFromTrueAltitude).</summary>
        public readonly double AltApparent;

        /// <summary>Topocentric true azimuth of the centre, clockwise from north, [0, 360).</summary>
        public readonly double Azimuth;

        /// <summary>
        /// Geocentric calculated altitude Hc of the centre at the observer's position: SightReduction.HcZn from the
        /// almanac GHA and Dec. The navigator's Ho, reduced from a perfect sextant reading, should equal this.
        /// </summary>
        public readonly double Hc;

        /// <summary>Geocentric azimuth Zn that goes with <see cref="Hc"/>, [0, 360).</summary>
        public readonly double Zn;

        /// <summary>Topocentric semi-diameter, arcminutes (augmented for the Moon; 0 for stars).</summary>
        public readonly double SemiDiameterArcmin;

        /// <summary>Creates a value from its parts.</summary>
        public Horizontal(double altTrue, double altApparent, double azimuth, double hc, double zn, double semiDiameterArcmin)
        {
            AltTrue = altTrue;
            AltApparent = altApparent;
            Azimuth = azimuth;
            Hc = hc;
            Zn = zn;
            SemiDiameterArcmin = semiDiameterArcmin;
        }
    }
}
