using System;
using System.Globalization;
using NUnit.Framework;

namespace Landfall.Core.Tests
{
    /// <summary>StarField's cheap path against the full StarPlace pipeline.</summary>
    public class StarFieldTests
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // Instants spread over the app's range (UT1 days since J2000.0).
        static readonly double[] Instants =
        {
            UtTime.FromCalendar(2000, 1, 1, 12, 0, 0),
            UtTime.FromCalendar(2013, 8, 20, 3, 0, 0),
            UtTime.FromCalendar(2026, 11, 23, 22, 30, 0),
            UtTime.FromCalendar(2040, 4, 2, 6, 0, 0),
        };

        // What the cheap path leaves out, for a star more than 20° from the Sun: light deflection (at most
        // 0.004″·cot(10°) = 0.023″), second-order aberration (~(v/c)² ≈ 1e-8 rad, 0.002″) and float rounding of a
        // unit vector (~6e-8, 0.012″). 0.05″ bounds their sum.
        const double CheapPathBoundArcsec = 0.05;

        static double Sep(in Vec3d a, in Vec3d b) =>
            Math.Atan2(Vec3d.Cross(a, b).Length, Vec3d.Dot(a, b)) * Angles.RadToDeg * 3600.0;

        static Vec3d FieldDir(StarField f, int i) =>
            new Vec3d(f.DirectionsOfDate[3 * i], f.DirectionsOfDate[3 * i + 1], f.DirectionsOfDate[3 * i + 2]);

        [Test]
        public void CheapPathMatchesStarPlaceOnTheSameCatalogEntries()
        {
            BrightStar[] stars = BrightStarAsset.Stars;
            var field = new StarField(stars);
            Assert.That(field.Count, Is.EqualTo(stars.Length));
            Assert.That(field.DirectionsOfDate.Length, Is.EqualTo(3 * stars.Length));
            foreach (double ut in Instants)
            {
                StarEpoch e = StarEpoch.At(ut);
                field.Update(in e);
                Vec3d sun = -e.SunToEarthUnit; // geocentric Sun direction, ICRS axes
                double worstFar = 0.0, worstAll = 0.0;
                for (int i = 0; i < stars.Length; i++)
                {
                    StarAstrometry a = stars[i].ToAstrometry();
                    double sep = Sep(FieldDir(field, i), StarPlace.ApparentOfDate(in a, in e));
                    worstAll = Math.Max(worstAll, sep);
                    double elong = Math.Acos(Vec3d.Dot(StarPlace.GeocentricAstrometric(in a, in e), sun)) * Angles.RadToDeg;
                    if (elong > 20.0) worstFar = Math.Max(worstFar, sep);
                }
                Console.WriteLine(UtTime.ToDateTime(ut).ToString("yyyy-MM-dd HH:mm", Inv) + ": StarField vs StarPlace worst "
                    + worstFar.ToString("F4", Inv) + "\" (stars > 20 deg from the Sun), " + worstAll.ToString("F4", Inv) + "\" (all)");
                Assert.That(worstFar, Is.LessThanOrEqualTo(CheapPathBoundArcsec));
            }
        }

        [Test]
        public void NavStarsInTheFieldAgreeWithAlmanacStar()
        {
            BrightStar[] stars = BrightStarAsset.Stars;
            var field = new StarField(stars);
            double worst = 0.0;
            string at = "";
            foreach (double ut in Instants)
            {
                StarEpoch e = StarEpoch.At(ut);
                field.Update(in e);
                for (int k = 0; k < NavStars.Count; k++)
                {
                    int i = field.NavStarFieldIndex[k];
                    double sep = Sep(FieldDir(field, i), StarPlace.ApparentOfDate(in NavStars.All[k], in e));
                    if (sep > worst) { worst = sep; at = NavStars.Names[k] + " " + UtTime.ToDateTime(ut).ToString("yyyy-MM-dd", Inv); }
                }
            }
            Console.WriteLine("StarField (BSC5) vs Almanac.Star (Hipparcos) worst " + worst.ToString("F2", Inv) + "\" at " + at);
            // Catalog difference (see BrightStarCatalogTests) plus parallax and proper-motion drift; 1' is the contract.
            Assert.That(worst / 60.0, Is.LessThanOrEqualTo(1.0));
        }

#if !UNITY_5_3_OR_NEWER
        [Test]
        public void UpdateWithEpochDoesNotAllocate()
        {
            var field = new StarField(BrightStarAsset.Stars);
            StarEpoch e = StarEpoch.At(Instants[2]);
            field.Update(in e); // warm up (JIT)
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int k = 0; k < 10; k++) field.Update(in e);
            long epochBytes = GC.GetAllocatedBytesForCurrentThread() - before;

            field.Update(Instants[1]);
            before = GC.GetAllocatedBytesForCurrentThread();
            field.Update(Instants[3]);
            long utBytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Console.WriteLine("StarField.Update(in StarEpoch): " + epochBytes + " bytes over 10 calls; Update(ut): "
                + utBytes + " bytes per call (engine time object, rotation and state vectors), " + field.Count + " stars");
            Assert.That(epochBytes, Is.EqualTo(0));
        }
#endif
    }
}
