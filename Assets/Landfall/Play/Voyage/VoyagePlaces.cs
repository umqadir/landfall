using System;
using Landfall.Common;
using Landfall.Core;
using UnityEngine;

namespace Landfall.Play
{
    /// <summary>
    /// Where and when each beat of the voyage happens. Times come from Core (meridian passage, the Sun's altitude);
    /// the random place of beat 8 is rejected over land with the desk's baked land mask.
    /// </summary>
    public static class VoyagePlaces
    {
        /// <summary>Home waters: mid-Atlantic, Polaris comfortably up.</summary>
        public const double HomeLatDeg = World.DefaultLatitudeDeg, HomeLonDeg = World.DefaultLongitudeDeg;

        /// <summary>Sun's true altitude for star sights: early nautical twilight. Core's visibility model gives a horizon
        /// contrast of 0.98 and stars to about magnitude 4.4 there.</summary>
        public const double StarSightSunAltDeg = -7.0;

        /// <summary>Beat 8: open ocean below this latitude, at least this far from any coast (degrees), on a date within
        /// this many days of the device clock, with the DR this many nautical miles off.</summary>
        public const double LostMaxAbsLatDeg = 60.0, LostMinSeaDistanceDeg = 2.0, LostDateSpanDays = 730.0;
        public const double LostDrMinNm = 30.0, LostDrMaxNm = 120.0;

        const string LandMaskResource = "Desk/LandMask50m";

        static Observer At(double latDeg, double lonDeg) =>
            new Observer(latDeg, lonDeg, 3.6, Corrections.StandardTemperatureC, Corrections.StandardPressureHpa);

        /// <summary>UT of local apparent noon (the Sun's upper transit over lonDeg) on the local date of the clock.</summary>
        public static double LocalNoonUt(DateTime clockUtc, double lonDeg)
        {
            DateTime local = clockUtc.AddHours(lonDeg / 15.0);
            double meanNoon = UtTime.FromCalendar(local.Year, local.Month, local.Day, 12, 0, 0.0) - lonDeg / 360.0;
            return MeridianPassage.TransitUt(NavBody.Sun, meanNoon, lonDeg);
        }

        /// <summary>UT of the Sun's lower transit after that noon: the middle of the night.</summary>
        public static double LocalMidnightUt(double noonUt, double lonDeg) =>
            MeridianPassage.TransitUt(NavBody.Sun, noonUt + 0.5, lonDeg, upper: false);

        /// <summary>UT at which the Sun's true altitude falls through <paramref name="sunAltDeg"/> after noon
        /// (<paramref name="direction"/> +1, evening) or rises through it before noon (-1, morning); NaN when the Sun
        /// never gets that low.</summary>
        public static double TwilightUt(double noonUt, double latDeg, double lonDeg, double sunAltDeg, int direction)
        {
            var o = At(latDeg, lonDeg);
            const double step = 10.0 / 1440.0;
            double a = noonUt;
            for (int i = 0; i < 13 * 6; i++)
            {
                double b = a + direction * step;
                if (Landfall.Core.Sky.SunAltitude(b, o) < sunAltDeg)
                {
                    for (int k = 0; k < 30; k++)
                    {
                        double m = 0.5 * (a + b);
                        if (Landfall.Core.Sky.SunAltitude(m, o) < sunAltDeg) b = m; else a = m;
                    }
                    return 0.5 * (a + b);
                }
                a = b;
            }
            return double.NaN;
        }

        /// <summary>That evening's star-sight twilight at a place.</summary>
        public static DateTime EveningStarTime(DateTime clockUtc, double latDeg, double lonDeg) =>
            UtTime.ToDateTime(TwilightUt(LocalNoonUt(clockUtc, lonDeg), latDeg, lonDeg, StarSightSunAltDeg, +1));

        /// <summary>
        /// Beat 8: a random open-ocean position (|lat| &lt; 60°, at least <see cref="LostMinSeaDistanceDeg"/> from land),
        /// a random date within two years of the clock at that place's evening or morning star twilight, and a DR
        /// 30 to 120 nautical miles off in a random direction.
        /// </summary>
        public static void DrawLost(System.Random rng, DateTime clockUtc, out double latDeg, out double lonDeg, out DateTime utc,
            out double drLatDeg, out double drLonDeg)
        {
            var mask = Resources.Load<TextAsset>(LandMaskResource);
            if (mask == null) throw new InvalidOperationException("VoyagePlaces: Resources/" + LandMaskResource + ".bytes is missing.");
            var data = mask.GetData<byte>();
            int n = Coastlines.ReadLandMaskHeader(data.Length, i => data[i]);
            try
            {
                double s = Math.Sin(LostMaxAbsLatDeg * Math.PI / 180.0);
                for (int attempt = 0; attempt < 1000; attempt++)
                {
                    latDeg = Math.Asin((rng.NextDouble() * 2.0 - 1.0) * s) * 180.0 / Math.PI;   // uniform over the sphere's band
                    lonDeg = Angles.Norm180(rng.NextDouble() * 360.0);
                    float d = SampleMask(data, n, latDeg, lonDeg);
                    if (!(d <= -LostMinSeaDistanceDeg)) continue;

                    DateTime day = clockUtc.AddDays((rng.NextDouble() * 2.0 - 1.0) * LostDateSpanDays);
                    double ut = TwilightUt(LocalNoonUt(day, lonDeg), latDeg, lonDeg, StarSightSunAltDeg, rng.Next(2) == 0 ? +1 : -1);
                    if (double.IsNaN(ut)) continue;
                    utc = UtTime.ToDateTime(ut);

                    double nm = LostDrMinNm + rng.NextDouble() * (LostDrMaxNm - LostDrMinNm);
                    EqualAltitudeCircle.Destination(latDeg, lonDeg, rng.NextDouble() * 360.0, nm / 60.0, out drLatDeg, out drLonDeg);
                    return;
                }
                throw new InvalidOperationException("VoyagePlaces: no open-ocean draw in 1000 attempts.");
            }
            finally
            {
                Resources.UnloadAsset(mask);
            }
        }

        // Signed distance to the coast in degrees (+ land, - sea), nearest texel of the baked cube mask. Face table as
        // documented with the bake (Coastlines.LoadLandMask, CoastlineMaskTests).
        static float SampleMask(Unity.Collections.NativeArray<byte> raw, int n, double latDeg, double lonDeg)
        {
            Vector3 d = Coastlines.MaskDirection(latDeg, lonDeg);
            float ax = Mathf.Abs(d.x), ay = Mathf.Abs(d.y), az = Mathf.Abs(d.z);
            int face; float sc, tc, ma;
            if (ax >= ay && ax >= az) { face = d.x > 0 ? 0 : 1; ma = ax; sc = d.x > 0 ? -d.z : d.z; tc = -d.y; }
            else if (ay >= az) { face = d.y > 0 ? 2 : 3; ma = ay; sc = d.x; tc = d.y > 0 ? d.z : -d.z; }
            else { face = d.z > 0 ? 4 : 5; ma = az; sc = d.z > 0 ? d.x : -d.x; tc = -d.y; }
            int col = Mathf.Clamp((int)((sc / ma + 1) * 0.5f * n), 0, n - 1);
            int row = Mathf.Clamp((int)((tc / ma + 1) * 0.5f * n), 0, n - 1);
            int o = Coastlines.LandMaskHeaderBytes + ((face * n + row) * n + col) * 2;
            return Mathf.HalfToFloat((ushort)(raw[o] | raw[o + 1] << 8));
        }

        /// <summary>Great-circle distance in nautical miles between two positions.</summary>
        public static double DistanceNm(double lat1, double lon1, double lat2, double lon2)
        {
            Vec3d a = EqualAltitudeCircle.ToVector(lat1, lon1), b = EqualAltitudeCircle.ToVector(lat2, lon2);
            return Math.Atan2(Vec3d.Cross(a, b).Length, Vec3d.Dot(a, b)) * Angles.RadToDeg * 60.0;
        }
    }
}
