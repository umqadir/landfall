using System;

namespace Landfall.Core
{
    /// <summary>
    /// The apparent sky of one observer: rotation from the equator-of-date frame to the local horizon, topocentric
    /// true and apparent altitude and azimuth of the Almanac bodies and the navigational stars, Sun altitude and
    /// twilight phase.
    /// Frames: equator of date is right-handed, +X true equinox, +Y RA 6h, +Z north celestial pole. The
    /// horizon frame uses Unity's left-handed axes, +X east, +Y up (the ellipsoid normal), +Z north, so the rotation
    /// between them has determinant −1. The Earth is the WGS 84 ellipsoid; polar motion and the deflection of the
    /// vertical are ignored (sub-arcsecond and a few arcseconds respectively).
    /// The static entry points call the ephemeris (which allocates a little inside the vendored engine);
    /// <see cref="SkySnapshot"/> computes the ephemeris once per frame and answers queries without allocating.
    /// </summary>
    public static class Sky
    {
        /// <summary>WGS 84 flattening.</summary>
        public const double EarthFlattening = 1.0 / 298.257223563;

        /// <summary>Earth rotation rate, radians per second of UT1 (IERS conventions value 7.292115e-5).</summary>
        public const double EarthRotationRadPerS = 7.292115e-5;

        /// <summary>Speed of light, km/s.</summary>
        public const double SpeedOfLightKmS = 299792.458;

        /// <summary>True altitude of the Sun's centre at sunrise and sunset, degrees: −(16′ SD + 34′ refraction).</summary>
        public const double SunriseAltDeg = -50.0 / 60.0;

        /// <summary>Darker limit of civil twilight, degrees.</summary>
        public const double CivilTwilightAltDeg = -6.0;

        /// <summary>Darker limit of nautical twilight, degrees.</summary>
        public const double NauticalTwilightAltDeg = -12.0;

        /// <summary>Darker limit of astronomical twilight, degrees.</summary>
        public const double AstronomicalTwilightAltDeg = -18.0;

        const double KmPerAu = 149597870.7;

        // ------------------------------------------------------------------ frames

        /// <summary>
        /// Rotation taking a unit vector in the Earth-fixed true-of-date frame (+X Greenwich meridian on the true
        /// equator, +Y 90° E, +Z north pole) to the horizon frame (+X east, +Y up, +Z north) at geodetic latitude and
        /// east longitude. Rows: east, up, north. Determinant −1.
        /// </summary>
        public static Mat3d EarthFixedToHorizon(double latDeg, double lonDeg)
        {
            SightReduction.SinCosDeg(latDeg, out double sp, out double cp);
            SightReduction.SinCosDeg(lonDeg, out double sl, out double cl);
            return new Mat3d(
                -sl, cl, 0.0,
                cp * cl, cp * sl, sp,
                -sp * cl, -sp * sl, cp);
        }

        /// <summary>
        /// Rotation taking a unit vector in the equator-of-date frame to the horizon frame for an observer at geodetic
        /// latitude and east longitude when the Greenwich hour angle of Aries is ghaAriesDeg. Local sidereal angle
        /// θ = GHA Aries + longitude; rows east (−sin θ, cos θ, 0), up (cos φ cos θ, cos φ sin θ, sin φ),
        /// north (−sin φ cos θ, −sin φ sin θ, cos φ). Allocation-free.
        /// </summary>
        public static Mat3d EquatorOfDateToHorizonFromGhaAries(double ghaAriesDeg, double latDeg, double lonDeg) =>
            EarthFixedToHorizon(latDeg, ghaAriesDeg + lonDeg);

        /// <summary>
        /// Rotation taking a unit vector in the equator-of-date frame to the horizon frame at UT1 `ut` (days since
        /// J2000.0) for an observer at geodetic latitude and east longitude. Uses GHA Aries of date (apparent sidereal
        /// time). The inverse is the transpose (<see cref="HorizonToEquatorOfDate"/>).
        /// </summary>
        public static Mat3d EquatorOfDateToHorizon(double ut, double latDeg, double lonDeg) =>
            EquatorOfDateToHorizonFromGhaAries(Almanac.GhaAries(ut), latDeg, lonDeg);

        /// <summary>Inverse of <see cref="EquatorOfDateToHorizon(double, double, double)"/>: horizon frame → equator of date.</summary>
        public static Mat3d HorizonToEquatorOfDate(double ut, double latDeg, double lonDeg) =>
            EquatorOfDateToHorizon(ut, latDeg, lonDeg).Transposed;

        /// <summary>
        /// The observer's geocentric position in the Earth-fixed true-of-date frame, km: a point at height
        /// HeightOfEyeM above the WGS 84 ellipsoid at geodetic latitude/longitude.
        /// </summary>
        public static Vec3d ObserverPositionKm(in Observer o)
        {
            const double a = Almanac.EarthEquatorialRadiusKm;
            const double e2 = EarthFlattening * (2.0 - EarthFlattening);
            SightReduction.SinCosDeg(o.LatDeg, out double sp, out double cp);
            SightReduction.SinCosDeg(o.LonDeg, out double sl, out double cl);
            double n = a / Math.Sqrt(1.0 - e2 * sp * sp);
            double h = o.HeightOfEyeM / 1000.0;
            double rc = (n + h) * cp;
            return new Vec3d(rc * cl, rc * sl, (n * (1.0 - e2) + h) * sp);
        }

        // ------------------------------------------------------------------ bodies and stars

        /// <summary>
        /// Topocentric place of a Sun/Moon/planet at UT1 `ut` for the observer, plus the geocentric Hc/Zn.
        /// Calls <see cref="Almanac.Body"/> (allocates inside the engine); use <see cref="SkySnapshot"/> per frame.
        /// </summary>
        public static Horizontal Body(NavBody body, double ut, in Observer observer)
        {
            BodyAlmanac b = Almanac.Body(body, ut);
            return Place(b.Gha, b.Dec, b.DistanceAu * KmPerAu, RadiusKm(body), observer, out _);
        }

        /// <summary>
        /// Direction of a body's centre in the horizon frame (unit vector), unrefracted or lifted by refraction
        /// (azimuth kept). Calls the ephemeris.
        /// </summary>
        public static Vec3d BodyDirection(NavBody body, double ut, in Observer observer, bool refracted)
        {
            BodyAlmanac b = Almanac.Body(body, ut);
            Horizontal h = Place(b.Gha, b.Dec, b.DistanceAu * KmPerAu, RadiusKm(body), observer, out Vec3d dir);
            return refracted ? Direction(h.AltApparent, h.Azimuth) : dir;
        }

        /// <summary>
        /// Topocentric semi-diameter of a body's disc, arcminutes: sin SD = R / topocentric distance, with the
        /// radii of <see cref="Almanac"/> (Moon 0.2724 Earth radii). For the Moon this is the augmented semi-diameter.
        /// </summary>
        public static double BodySemiDiameterTopocentricArcmin(NavBody body, double ut, in Observer observer) =>
            Body(body, ut, observer).SemiDiameterArcmin;

        /// <summary>
        /// Topocentric place of navigational star `navStarIndex` (0 = Polaris, 1..57 Almanac number): apparent place
        /// of date (StarPlace) seen from the observer, with diurnal aberration; no diurnal parallax.
        /// </summary>
        public static Horizontal Star(int navStarIndex, double ut, in Observer observer)
        {
            StarEpoch e = StarEpoch.At(ut);
            return Star(navStarIndex, e, Almanac.GhaAries(ut), observer, out _);
        }

        /// <summary>As <see cref="Star(int, double, in Observer)"/> with a precomputed epoch and GHA Aries. Allocation-free.</summary>
        public static Horizontal Star(int navStarIndex, in StarEpoch epoch, double ghaAriesDeg, in Observer observer,
                                      out Vec3d direction)
        {
            Vec3d v = StarPlace.ApparentOfDate(in NavStars.All[navStarIndex], in epoch);
            v.ToSpherical(out double ra, out double dec);
            return Place(Angles.Norm360(ghaAriesDeg - ra), dec, 0.0, 0.0, observer, out direction);
        }

        /// <summary>
        /// Topocentric place of a body given its almanac GHA and Dec (degrees) and equatorial horizontal parallax
        /// (arcminutes; 0 for a star, the distance then being infinite). The distance is a / sin HP with the Almanac's
        /// a = 6378.137 km. No semi-diameter is known, so <see cref="Horizontal.SemiDiameterArcmin"/> is 0. Allocation-free.
        /// </summary>
        public static Horizontal FromGhaDec(double ghaDeg, double decDeg, double hpArcmin, in Observer observer)
        {
            double dist = hpArcmin > 0.0 ? Almanac.EarthEquatorialRadiusKm / Angles.Sind(hpArcmin / 60.0) : 0.0;
            return Place(ghaDeg, decDeg, dist, 0.0, observer, out _);
        }

        /// <summary>
        /// The core of every entry point. GHA/Dec (geocentric apparent, true equator of date) and geocentric distance
        /// (km; 0 = infinitely far) → horizon-frame direction from the observer (unit vector, unrefracted), and the
        /// Horizontal record. Allocation-free.
        /// Steps: body vector in the Earth-fixed frame of date (longitude −GHA); minus the observer's position on the
        /// ellipsoid; rotate to the horizon; add diurnal aberration (observer velocity ω × r, eastward, over c; at most
        /// 0.32″); altitude and azimuth; refraction; geocentric Hc/Zn by SightReduction.HcZn at the same latitude.
        /// </summary>
        public static Horizontal Place(double ghaDeg, double decDeg, double distanceKm, double radiusKm,
                                       in Observer observer, out Vec3d direction)
        {
            Vec3d u = Vec3d.FromSpherical(-ghaDeg, decDeg);
            Mat3d m = EarthFixedToHorizon(observer.LatDeg, observer.LonDeg);
            Vec3d obs = ObserverPositionKm(observer);
            Vec3d h;
            double sd = 0.0;
            if (distanceKm > 0.0)
            {
                Vec3d r = u * distanceKm - obs;
                double topo = r.Length;
                h = m.Mul(r) * (1.0 / topo);
                if (radiusKm > 0.0) sd = Angles.DegToArcmin(Angles.Asind(radiusKm / topo));
            }
            else
            {
                h = m.Mul(u);
            }

            // Diurnal aberration: the observer moves east at ω·(distance from the axis).
            double vOverC = EarthRotationRadPerS * Math.Sqrt(obs.X * obs.X + obs.Y * obs.Y) / SpeedOfLightKmS;
            h = new Vec3d(h.X + vOverC, h.Y, h.Z).Normalized;
            direction = h;

            double alt = Math.Atan2(h.Y, Math.Sqrt(h.X * h.X + h.Z * h.Z)) * Angles.RadToDeg;
            double az = Angles.Norm360(Math.Atan2(h.X, h.Z) * Angles.RadToDeg);
            double app = Corrections.ApparentFromTrueAltitude(alt, observer.TemperatureC, observer.PressureHpa);
            SightReduction.HcZn(observer.LatDeg, decDeg, SightReduction.Lha(ghaDeg, observer.LonDeg), out double hc, out double zn);
            return new Horizontal(alt, app, az, hc, zn, sd);
        }

        /// <summary>Unit vector in the horizon frame for an altitude and azimuth (degrees).</summary>
        public static Vec3d Direction(double altDeg, double azimuthDeg)
        {
            SightReduction.SinCosDeg(altDeg, out double sa, out double ca);
            SightReduction.SinCosDeg(azimuthDeg, out double sz, out double cz);
            return new Vec3d(ca * sz, sa, ca * cz);
        }

        /// <summary>Altitude and azimuth (degrees) of a horizon-frame direction.</summary>
        public static void AltAz(in Vec3d dir, out double altDeg, out double azimuthDeg)
        {
            altDeg = Math.Atan2(dir.Y, Math.Sqrt(dir.X * dir.X + dir.Z * dir.Z)) * Angles.RadToDeg;
            azimuthDeg = Angles.Norm360(Math.Atan2(dir.X, dir.Z) * Angles.RadToDeg);
        }

        /// <summary>Body radius, km, as used by <see cref="Almanac"/> for the semi-diameter.</summary>
        public static double RadiusKm(NavBody body)
        {
            switch (body)
            {
                case NavBody.Sun: return Almanac.SunRadiusKm;
                case NavBody.Moon: return Almanac.MoonRadiusInEarthRadii * Almanac.EarthEquatorialRadiusKm;
                case NavBody.Venus: return Almanac.VenusRadiusKm;
                case NavBody.Mars: return Almanac.MarsRadiusKm;
                case NavBody.Jupiter: return Almanac.JupiterRadiusKm;
                case NavBody.Saturn: return Almanac.SaturnRadiusKm;
                default: throw new ArgumentOutOfRangeException(nameof(body));
            }
        }

        // ------------------------------------------------------------------ Sun and twilight

        /// <summary>Topocentric true (unrefracted) altitude of the Sun's centre, degrees. Calls the ephemeris.</summary>
        public static double SunAltitude(double ut, in Observer observer) => Body(NavBody.Sun, ut, observer).AltTrue;

        /// <summary>Twilight phase for a true altitude of the Sun's centre (limits in <see cref="TwilightPhase"/>).</summary>
        public static TwilightPhase Twilight(double sunAltTrueDeg)
        {
            if (sunAltTrueDeg >= SunriseAltDeg) return TwilightPhase.Day;
            if (sunAltTrueDeg >= CivilTwilightAltDeg) return TwilightPhase.Civil;
            if (sunAltTrueDeg >= NauticalTwilightAltDeg) return TwilightPhase.Nautical;
            if (sunAltTrueDeg >= AstronomicalTwilightAltDeg) return TwilightPhase.Astronomical;
            return TwilightPhase.Night;
        }
    }
}
