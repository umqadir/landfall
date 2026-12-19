using System;

namespace Landfall.Core
{
    /// <summary>
    /// Dead reckoning on the sphere (1' of great circle = 1 nm). Degrees, longitude east-positive.
    /// <see cref="Advance"/> is the rhumb line by Mercator sailing (Bowditch: course and distance along a rhumb
    /// line, latitude difference D cos C, longitude difference from the meridional-part difference). Mid-latitude
    /// sailing is the approximation of this with cos(mean latitude); for a run of a few tens of miles the two
    /// differ by far less than 0.01 nm. <see cref="AdvanceGreatCircle"/> is the great-circle destination.
    /// </summary>
    public static class Sailings
    {
        /// <summary>
        /// Position after running <paramref name="distanceNm"/> on true course <paramref name="courseTrueDeg"/>
        /// along a rhumb line (Mercator sailing). Latitude is limited to [-90, 90]; longitude is returned in (-180, 180].
        /// </summary>
        public static void Advance(double latDeg, double lonDeg, double courseTrueDeg, double distanceNm,
                                   out double lat2Deg, out double lon2Deg)
        {
            SightReduction.SinCosDeg(courseTrueDeg, out double sc, out double cc);
            double dLatDeg = distanceNm * cc / SightReduction.NmPerDegree;
            double lat2 = latDeg + dLatDeg;
            if (lat2 > 90.0) lat2 = 90.0;
            if (lat2 < -90.0) lat2 = -90.0;

            double phi1 = latDeg * Angles.DegToRad, phi2 = lat2 * Angles.DegToRad;
            double dPhi = phi2 - phi1;
            double q;
            if (Math.Abs(dPhi) > 1e-12)
            {
                double dPsi = Math.Log(Math.Tan(Math.PI / 4.0 + phi2 / 2.0) / Math.Tan(Math.PI / 4.0 + phi1 / 2.0));
                q = dPhi / dPsi;
            }
            else
            {
                q = Math.Cos(phi1);
            }

            double dLonDeg = q > 1e-15 ? distanceNm * sc / SightReduction.NmPerDegree / q : 0.0;
            lat2Deg = lat2;
            lon2Deg = Angles.Norm180(lonDeg + dLonDeg);
        }

        /// <summary>
        /// Destination after <paramref name="distanceNm"/> along the great circle that leaves the start on
        /// initial true course <paramref name="courseTrueDeg"/>.
        /// </summary>
        public static void AdvanceGreatCircle(double latDeg, double lonDeg, double courseTrueDeg, double distanceNm,
                                              out double lat2Deg, out double lon2Deg)
        {
            EqualAltitudeCircle.Destination(latDeg, lonDeg, courseTrueDeg,
                distanceNm / SightReduction.NmPerDegree, out lat2Deg, out lon2Deg);
        }
    }
}
