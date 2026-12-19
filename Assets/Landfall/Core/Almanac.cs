using System;
using CosineKitty;

namespace Landfall.Core
{
    /// <summary>Almanac quantities at a UT given as days since J2000.0.</summary>
    public static partial class Almanac
    {
        /// <summary>Earth equatorial radius, km. The Almanac's horizontal parallax is sin HP = a / r with this a
        /// (the same radius as JPL Horizons' geocentric header, WGS 84 / IERS).</summary>
        public const double EarthEquatorialRadiusKm = 6378.137;

        /// <summary>Moon radius in Earth equatorial radii. Nautical Almanac 2019, Sight Reduction Procedures,
        /// step 5: "Moon: SD = 0.2724 HP" (p. 281). Used as
        /// sin SD = k sin HP, i.e. a lunar radius of 0.2724 × 6378.137 = 1737.4 km (the IAU mean radius).</summary>
        public const double MoonRadiusInEarthRadii = 0.2724;

        /// <summary>Solar radius, km: IAU 2015 Resolution B3 nominal value (also Astronomy Engine's SUN_RADIUS_KM).</summary>
        public const double SunRadiusKm = 695700.0;

        /// <summary>Equatorial radii, km, from the IAU WGCCRE report 2015 (Archinal et al. 2018,
        /// Celest. Mech. Dyn. Astr. 130:22, table 2). Jupiter's equals Astronomy Engine's JUPITER_EQUATORIAL_RADIUS_KM.</summary>
        public const double VenusRadiusKm = 6051.8, MarsRadiusKm = 3396.19, JupiterRadiusKm = 71492.0, SaturnRadiusKm = 60268.0;

        const double KmPerAu = Astronomy.KM_PER_AU;

        /// <summary>Greenwich hour angle of Aries (apparent sidereal time × 15), degrees in [0, 360).</summary>
        public static double GhaAries(double ut) =>
            Angles.Norm360(Astronomy.SiderealTime(new AstroTime(ut)) * 15.0);

        /// <summary>
        /// GHA, Dec, SHA, semi-diameter, horizontal parallax, magnitude and distance of a body at UT1 `ut`
        /// (days since J2000.0): geocentric apparent place referred to the true equator and equinox of date
        /// (light-time and aberration applied), the quantity the Nautical Almanac tabulates. Venus is the centre
        /// of the disk, not the Almanac's phase-corrected centre of light. Moon, sidereal time, precession-nutation,
        /// magnitude and the ΔT model are Astronomy Engine's; Sun and planet positions use the fuller VSOP87 series in
        /// AlmanacVsop87 (the engine's own truncated series is 10″–20″ off for the planets).
        /// </summary>
        public static BodyAlmanac Body(NavBody body, double ut)
        {
            var time = new AstroTime(ut);
            double jx, jy, jz, distAu;
            if (body == NavBody.Moon)
            {
                // Astronomy Engine's GeoVector returns the geometric Moon. Light-time on the geocentric motion
                // (position at t − r/c) is the Moon's planetary aberration to first order: the light-time shift of
                // the Earth's own barycentric motion cancels the stellar aberration.
                StateVector s = Astronomy.GeoMoonState(time);
                distAu = Math.Sqrt(s.x * s.x + s.y * s.y + s.z * s.z);
                double tau = distAu / Astronomy.C_AUDAY;
                jx = s.x - s.vx * tau; jy = s.y - s.vy * tau; jz = s.z - s.vz * tau;
            }
            else
            {
                // Sun and planets from the fuller VSOP87 series (AlmanacVsop87). Planetary aberration (light-time plus
                // annual aberration, to first order in v/c) is the body's heliocentric position minus the Earth's,
                // both at t − τ. τ comes from the engine's own series: an error of 1e-4 au in it moves the result
                // by under 0.01″.
                AstroVector earthNow = Astronomy.HelioVector(CosineKitty.Body.Earth, time);
                double px = 0.0, py = 0.0, pz = 0.0, back;
                if (body == NavBody.Sun)
                {
                    distAu = earthNow.Length();
                    back = time.tt - distAu / Astronomy.C_AUDAY;
                }
                else
                {
                    AstroVector p = Astronomy.HelioVector(EngineBody(body), time);
                    double lx = p.x - earthNow.x, ly = p.y - earthNow.y, lz = p.z - earthNow.z;
                    back = time.tt - Math.Sqrt(lx * lx + ly * ly + lz * lz) / Astronomy.C_AUDAY;
                    AlmanacVsop87.Planet(body, back, out px, out py, out pz);
                    lx = px - earthNow.x; ly = py - earthNow.y; lz = pz - earthNow.z;
                    distAu = Math.Sqrt(lx * lx + ly * ly + lz * lz); // light-time range, as Horizons' "delta"
                }
                AlmanacVsop87.Earth(back, out double ex, out double ey, out double ez);
                jx = px - ex; jy = py - ey; jz = pz - ez;
            }

            double[,] m = Astronomy.Rotation_EQJ_EQD(time).rot;
            // RotateVector convention: out_i = sum_j rot[j, i] * in_j.
            double x = m[0, 0] * jx + m[1, 0] * jy + m[2, 0] * jz;
            double y = m[0, 1] * jx + m[1, 1] * jy + m[2, 1] * jz;
            double z = m[0, 2] * jx + m[1, 2] * jy + m[2, 2] * jz;
            double len = Math.Sqrt(x * x + y * y + z * z);
            double ra = Angles.Norm360(Angles.Atan2d(y, x));
            double dec = Angles.Asind(z / len);
            double gha = Angles.Norm360(Astronomy.SiderealTime(time) * 15.0 - ra);

            double distKm = distAu * KmPerAu;
            double sinHp = EarthEquatorialRadiusKm / distKm;
            double hpArcmin = Angles.DegToArcmin(Angles.Asind(sinHp));
            double sdArcmin = body == NavBody.Moon
                ? Angles.DegToArcmin(Angles.Asind(MoonRadiusInEarthRadii * sinHp))
                : Angles.DegToArcmin(Angles.Asind(RadiusKm(body) / distKm));

            double mag = Astronomy.Illumination(EngineBody(body), time).mag;
            return new BodyAlmanac(gha, dec, Angles.Norm360(360.0 - ra), sdArcmin, hpArcmin, mag, distAu);
        }

        static Body EngineBody(NavBody body)
        {
            switch (body)
            {
                case NavBody.Sun: return CosineKitty.Body.Sun;
                case NavBody.Moon: return CosineKitty.Body.Moon;
                case NavBody.Venus: return CosineKitty.Body.Venus;
                case NavBody.Mars: return CosineKitty.Body.Mars;
                case NavBody.Jupiter: return CosineKitty.Body.Jupiter;
                case NavBody.Saturn: return CosineKitty.Body.Saturn;
                default: throw new ArgumentOutOfRangeException(nameof(body));
            }
        }

        static double RadiusKm(NavBody body)
        {
            switch (body)
            {
                case NavBody.Sun: return SunRadiusKm;
                case NavBody.Moon: return MoonRadiusInEarthRadii * EarthEquatorialRadiusKm;
                case NavBody.Venus: return VenusRadiusKm;
                case NavBody.Mars: return MarsRadiusKm;
                case NavBody.Jupiter: return JupiterRadiusKm;
                case NavBody.Saturn: return SaturnRadiusKm;
                default: throw new ArgumentOutOfRangeException(nameof(body));
            }
        }
    }
}
