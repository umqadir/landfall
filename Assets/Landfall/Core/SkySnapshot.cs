namespace Landfall.Core
{
    /// <summary>
    /// The sky for one instant and one observer, computed once per frame. <see cref="Update"/> runs the ephemeris
    /// (GHA Aries, the six Almanac bodies, the star epoch; the vendored engine allocates a little inside it).
    /// Everything else (<see cref="SetObserver"/>, <see cref="Body"/>, <see cref="BodyDirection"/>,
    /// <see cref="Star"/>, <see cref="StarDirection"/>) reuses those results and does not allocate.
    /// </summary>
    public sealed class SkySnapshot
    {
        const int BodyCount = 6;
        const double KmPerAu = 149597870.7;

        readonly BodyAlmanac[] _almanac = new BodyAlmanac[BodyCount];
        readonly Horizontal[] _horizontal = new Horizontal[BodyCount];
        readonly Vec3d[] _direction = new Vec3d[BodyCount];

        /// <summary>UT1 of the last <see cref="Update"/>, days since J2000.0.</summary>
        public double Ut { get; private set; }

        /// <summary>The observer the frame was evaluated for.</summary>
        public Observer Observer { get; private set; }

        /// <summary>GHA Aries at <see cref="Ut"/>, degrees.</summary>
        public double GhaAries { get; private set; }

        /// <summary>Equator-of-date → horizon rotation for <see cref="Observer"/> at <see cref="Ut"/> (determinant −1).</summary>
        public Mat3d EquatorToHorizon { get; private set; }

        /// <summary>Time-dependent star terms at <see cref="Ut"/>.</summary>
        public StarEpoch StarEpoch { get; private set; }

        /// <summary>Topocentric true altitude of the Sun's centre, degrees.</summary>
        public double SunAltitude => _horizontal[(int)NavBody.Sun].AltTrue;

        /// <summary>Twilight phase from <see cref="SunAltitude"/>.</summary>
        public TwilightPhase Twilight => Sky.Twilight(SunAltitude);

        /// <summary>Recomputes the ephemeris for UT1 `ut` and the sky for the observer.</summary>
        public void Update(double ut, in Observer observer)
        {
            Ut = ut;
            GhaAries = Almanac.GhaAries(ut);
            StarEpoch = StarEpoch.At(ut);
            for (int i = 0; i < BodyCount; i++) _almanac[i] = Almanac.Body((NavBody)i, ut);
            SetObserver(observer);
        }

        /// <summary>Moves the observer without changing the time: no ephemeris call, no allocation.</summary>
        public void SetObserver(in Observer observer)
        {
            Observer = observer;
            EquatorToHorizon = Sky.EquatorOfDateToHorizonFromGhaAries(GhaAries, observer.LatDeg, observer.LonDeg);
            for (int i = 0; i < BodyCount; i++)
            {
                BodyAlmanac b = _almanac[i];
                _horizontal[i] = Sky.Place(b.Gha, b.Dec, b.DistanceAu * KmPerAu, Sky.RadiusKm((NavBody)i), observer,
                                           out _direction[i]);
            }
        }

        /// <summary>Almanac (geocentric) quantities of a body at <see cref="Ut"/>.</summary>
        public BodyAlmanac AlmanacOf(NavBody body) => _almanac[(int)body];

        /// <summary>Topocentric place of a body.</summary>
        public Horizontal Body(NavBody body) => _horizontal[(int)body];

        /// <summary>Horizon-frame unit vector to a body's centre, unrefracted or refracted (azimuth kept).</summary>
        public Vec3d BodyDirection(NavBody body, bool refracted)
        {
            if (!refracted) return _direction[(int)body];
            Horizontal h = _horizontal[(int)body];
            return Sky.Direction(h.AltApparent, h.Azimuth);
        }

        /// <summary>Topocentric semi-diameter of a body, arcminutes (augmented for the Moon).</summary>
        public double BodySemiDiameterTopocentricArcmin(NavBody body) => _horizontal[(int)body].SemiDiameterArcmin;

        /// <summary>Topocentric place of navigational star `navStarIndex` (0 = Polaris, 1..57).</summary>
        public Horizontal Star(int navStarIndex)
        {
            StarEpoch e = StarEpoch;
            return Sky.Star(navStarIndex, e, GhaAries, Observer, out _);
        }

        /// <summary>Horizon-frame unit vector to a navigational star, unrefracted or refracted.</summary>
        public Vec3d StarDirection(int navStarIndex, bool refracted)
        {
            StarEpoch e = StarEpoch;
            Horizontal h = Sky.Star(navStarIndex, e, GhaAries, Observer, out Vec3d dir);
            return refracted ? Sky.Direction(h.AltApparent, h.Azimuth) : dir;
        }
    }
}
