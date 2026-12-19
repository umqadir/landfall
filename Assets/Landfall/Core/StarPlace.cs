using System;
using CosineKitty;

namespace Landfall.Core
{
    /// <summary>
    /// Everything in the apparent-place computation that depends only on time, for one instant.
    /// Built by <see cref="At"/>; reuse it for every star at that instant.
    /// </summary>
    public readonly struct StarEpoch
    {
        /// <summary>UT1, days since J2000.0.</summary>
        public readonly double Ut;

        /// <summary>TT (taken equal to TDB), days since J2000.0 TT; from the engine's ΔT model.</summary>
        public readonly double Tt;

        /// <summary>Rotation ICRS → true equator and equinox of date: frame bias, then precession, then nutation.</summary>
        public readonly Mat3d IcrsToTrueOfDate;

        /// <summary>Earth's barycentric position, AU (engine EQJ axes, used as ICRS axes).</summary>
        public readonly Vec3d EarthPosAu;

        /// <summary>Earth's barycentric velocity in units of the speed of light.</summary>
        public readonly Vec3d EarthVelC;

        /// <summary>Unit vector from the Sun to the Earth.</summary>
        public readonly Vec3d SunToEarthUnit;

        /// <summary>Sun–Earth distance, AU.</summary>
        public readonly double SunEarthAu;

        /// <summary>sqrt(1 − |v/c|²) for the Earth's barycentric velocity.</summary>
        public readonly double InverseLorentz;

        StarEpoch(double ut, double tt, Mat3d m, Vec3d earthPos, Vec3d earthVelC, Vec3d sunToEarthUnit, double sunEarthAu)
        {
            Ut = ut;
            Tt = tt;
            IcrsToTrueOfDate = m;
            EarthPosAu = earthPos;
            EarthVelC = earthVelC;
            SunToEarthUnit = sunToEarthUnit;
            SunEarthAu = sunEarthAu;
            InverseLorentz = Math.Sqrt(1.0 - Vec3d.Dot(earthVelC, earthVelC));
        }

        /// <summary>Computes the time-dependent terms for UT1 = ut (days since J2000.0).</summary>
        public static StarEpoch At(double ut)
        {
            var time = new AstroTime(ut);
            RotationMatrix r = Astronomy.Rotation_EQJ_EQD(time);
            // Engine convention: out_j = sum_i rot[i, j] * in_i, so the row-major matrix is the transpose.
            var pn = new Mat3d(
                r.rot[0, 0], r.rot[1, 0], r.rot[2, 0],
                r.rot[0, 1], r.rot[1, 1], r.rot[2, 1],
                r.rot[0, 2], r.rot[1, 2], r.rot[2, 2]);
            StateVector earth = Astronomy.BaryState(Body.Earth, time);
            StateVector sun = Astronomy.BaryState(Body.Sun, time);
            var e = new Vec3d(earth.x, earth.y, earth.z);
            var sunToEarth = new Vec3d(earth.x - sun.x, earth.y - sun.y, earth.z - sun.z);
            double c = Astronomy.C_AUDAY;
            return new StarEpoch(ut, time.tt, pn * FrameBias, e,
                new Vec3d(earth.vx / c, earth.vy / c, earth.vz / c),
                sunToEarth.Normalized, sunToEarth.Length);
        }

        // Frame bias ICRS → J2000.0 mean equator and equinox (IAU 2000), about 0.02″. Constants of ERFA eraBi00
        // (reference/raw/stars/erfa/bi00.c); matrix built as in eraBp00 (bp00.c):
        // rb = Rx(−depsbi)·Ry(dpsibi·sin eps0)·Rz(dra0), with ERFA's passive rotations (rx.c etc.).
        static readonly Mat3d FrameBias = BuildFrameBias();

        static Mat3d BuildFrameBias()
        {
            const double dpsibi = -0.041775, depsbi = -0.0068192, dra0 = -0.0146, eps0 = 84381.448; // arcsec
            double ry = dpsibi * Math.Sin(eps0 / 3600.0 * Angles.DegToRad);
            // ERFA's passive rotation by a equals Mat3d's active rotation by −a.
            return Mat3d.RotX(depsbi / 3600.0)
                 * Mat3d.RotY(-ry / 3600.0)
                 * Mat3d.RotZ(-dra0 / 3600.0);
        }
    }

    /// <summary>
    /// Apparent place of a star, geocentric, of date: space motion, annual parallax, light deflection by the Sun,
    /// annual aberration (relativistic), frame bias, precession and nutation. The sequence and formulas are those
    /// of the IAU SOFA/ERFA apparent-place chain (eraLdsun, eraAb), with the Earth's barycentric state and the
    /// precession–nutation matrix from the vendored Astronomy Engine. Light-time across the star's own motion
    /// is ignored, as in SOFA's catalog-to-apparent transformation.
    /// </summary>
    public static class StarPlace
    {
        // Schwarzschild radius of the Sun in AU, ERFA_SRS (reference/raw/stars/erfa/erfam.h).
        const double SrsAu = 1.97412574336e-8;

        const double AuKm = 149597870.7;
        const double AuPerParsec = 648000.0 / Math.PI;
        const double MasToRad = Math.PI / (180.0 * 3600000.0);
        const double DaysPerJulianYear = 365.25;

        /// <summary>Unit vector toward the star's apparent place, true equator and equinox of date.</summary>
        public static Vec3d ApparentOfDate(in StarAstrometry s, in StarEpoch e)
        {
            Vec3d p = GeocentricAstrometric(s, e);
            p = DeflectBySun(p, e);
            p = Aberrate(p, e);
            return e.IcrsToTrueOfDate.Mul(p);
        }

        /// <summary>
        /// Geocentric direction (unit vector, ICRS axes) at the epoch's TT, from rigorous linear space motion
        /// of the catalog entry and the Earth's barycentric position (annual parallax).
        /// </summary>
        public static Vec3d GeocentricAstrometric(in StarAstrometry s, in StarEpoch e)
        {
            Vec3d p = BarycentricPositionAu(s, e.Tt) - e.EarthPosAu;
            return p.Normalized;
        }

        /// <summary>Barycentric direction (unit vector, ICRS axes) at TT = tt days since J2000.0.</summary>
        public static Vec3d BarycentricDirection(in StarAstrometry s, double tt) =>
            BarycentricPositionAu(s, tt).Normalized;

        // Rigorous linear space motion (as SOFA eraStarpv/eraPmpx without the light-time terms), AU.
        static Vec3d BarycentricPositionAu(in StarAstrometry s, double tt)
        {
            double ra = s.RaDeg * Angles.DegToRad, dec = s.DecDeg * Angles.DegToRad;
            double sa = Math.Sin(ra), ca = Math.Cos(ra), sd = Math.Sin(dec), cd = Math.Cos(dec);
            double px = cd * ca, py = cd * sa, pz = sd;

            // Unknown parallax: place the star very far away (as NOVAS does) so parallax and RV vanish.
            double plx = s.ParallaxMas > 1e-6 ? s.ParallaxMas : 1e-6;
            double r = 1000.0 / plx * AuPerParsec;                      // AU
            double k = MasToRad / DaysPerJulianYear * r;                // AU/day per (mas/yr)
            double ma = s.PmRaCosDecMasYr * k, md = s.PmDecMasYr * k;
            double vr = s.ParallaxMas > 1e-6 ? s.RvKmS * 86400.0 / AuKm : 0.0;

            double vx = -ma * sa - md * sd * ca + vr * px;
            double vy = ma * ca - md * sd * sa + vr * py;
            double vz = md * cd + vr * pz;

            double dt = tt - (s.EpochJulianYear - 2000.0) * DaysPerJulianYear;
            return new Vec3d(r * px + vx * dt, r * py + vy * dt, r * pz + vz * dt);
        }

        // ERFA eraLdsun → eraLd(bm=1, p, q=p, e, em, dlim), source at infinity.
        static Vec3d DeflectBySun(in Vec3d p, in StarEpoch e)
        {
            double em = e.SunEarthAu;
            double em2 = em * em;
            double dlim = 1e-6 / (em2 > 1.0 ? em2 : 1.0);
            Vec3d u = e.SunToEarthUnit;
            double qdqpe = Vec3d.Dot(p, p + u);
            double w = SrsAu / em / (qdqpe > dlim ? qdqpe : dlim);
            Vec3d eq = Vec3d.Cross(u, p);
            Vec3d peq = Vec3d.Cross(p, eq);
            return p + w * peq;
        }

        // ERFA eraAb: relativistic annual aberration.
        static Vec3d Aberrate(in Vec3d p, in StarEpoch e)
        {
            Vec3d v = e.EarthVelC;
            double bm1 = e.InverseLorentz;
            double pdv = Vec3d.Dot(p, v);
            double w1 = 1.0 + pdv / (1.0 + bm1);
            double w2 = SrsAu / e.SunEarthAu;
            double x = p.X * bm1 + w1 * v.X + w2 * (v.X - pdv * p.X);
            double y = p.Y * bm1 + w1 * v.Y + w2 * (v.Y - pdv * p.Y);
            double z = p.Z * bm1 + w1 * v.Z + w2 * (v.Z - pdv * p.Z);
            double n = Math.Sqrt(x * x + y * y + z * z);
            return new Vec3d(x / n, y / n, z / n);
        }
    }
}
