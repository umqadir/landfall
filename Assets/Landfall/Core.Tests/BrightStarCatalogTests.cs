using System;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using NUnit.Framework;

namespace Landfall.Core.Tests
{
    /// <summary>Loads Assets/Landfall/Data/bright_stars.txt relative to this source file.</summary>
    public static class BrightStarAsset
    {
        static BrightStar[] _stars;

        /// <summary>Path of the asset.</summary>
        public static string FilePath([CallerFilePath] string here = "") =>
            Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here), "..", "Data", "bright_stars.txt"));

        /// <summary>Parsed asset (cached).</summary>
        public static BrightStar[] Stars => _stars ?? (_stars = BrightStarCatalog.Parse(File.ReadAllText(FilePath())));
    }

    /// <summary>Structure of the bright-star asset and its consistency with the Hipparcos nav-star table.</summary>
    public class BrightStarCatalogTests
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // BSC5 gives RA to 0.1 s and Dec to 1″ (V/50 ReadMe), so rounding alone is up to 0.75″ in RA·cos(dec) and
        // 0.5″ in Dec (0.9″ combined); FK5 vs ICRS adds under 0.1″. 2″ leaves room for BSC5's own measurement
        // errors while still catching a wrong component (BSC5 α1/α2 Cru, HR 4730/4731, are 4.2″ apart).
        const double CrossCatalogToleranceArcsec = 2.0;

        // HD numbers of alpha1 and alpha2 Centauri, as given in BSC5 (HR 5459, 5460) and I/239 (HIP 71683, 71681).
        const int AlphaCen1Hd = 128620, AlphaCen2Hd = 128621;

        static double Sep(in Vec3d a, in Vec3d b) =>
            Math.Atan2(Vec3d.Cross(a, b).Length, Vec3d.Dot(a, b)) * Angles.RadToDeg * 3600.0;

        [Test]
        public void ParsesEveryDataLine()
        {
            string text = File.ReadAllText(BrightStarAsset.FilePath());
            int data = 0;
            foreach (string line in text.Split('\n'))
                if (line.TrimEnd('\r').Length > 0 && line[0] != '#') data++;
            BrightStar[] stars = BrightStarAsset.Stars;
            Console.WriteLine("bright_stars.txt: " + stars.Length + " stars, " + text.Length + " characters");
            Assert.That(stars.Length, Is.EqualTo(data));
            Assert.That(stars.Length, Is.GreaterThan(8000));
        }

        [Test]
        public void FieldsAreInRange()
        {
            int prevHr = 0, noBv = 0;
            foreach (BrightStar s in BrightStarAsset.Stars)
            {
                Assert.That(s.Hr, Is.GreaterThan(prevHr), "HR numbers increase");
                prevHr = s.Hr;
                Assert.That(s.RaDeg, Is.GreaterThanOrEqualTo(0.0).And.LessThan(360.0));
                Assert.That(s.DecDeg, Is.InRange(-90.0, 90.0));
                Assert.That(s.Vmag, Is.LessThanOrEqualTo(6.5));
                Assert.That(Math.Abs(s.PmRaCosDecArcsecYr), Is.LessThan(10.0));
                Assert.That(Math.Abs(s.PmDecArcsecYr), Is.LessThan(10.0));
                if (double.IsNaN(s.BV)) noBv++;
                else Assert.That(s.BV, Is.InRange(-1.0, 5.0));
            }
            Console.WriteLine("stars without B-V: " + noBv);
        }

        [Test]
        public void AllNavStarsAreInTheFieldAndAgreeWithHipparcos()
        {
            BrightStar[] stars = BrightStarAsset.Stars;
            var field = new StarField(stars);
            double worst = 0.0;
            string worstName = "";
            for (int k = 0; k < NavStars.Count; k++)
            {
                int i = field.NavStarFieldIndex[k];
                Assert.That(i, Is.GreaterThanOrEqualTo(0), "nav star " + k + " " + NavStars.Names[k] + " (HD " + NavStars.All[k].Hd + ") not in field");
                Vec3d hip = StarPlace.BarycentricDirection(NavStars.All[k], 0.0);
                Vec3d bsc = Vec3d.FromSpherical(stars[i].RaDeg, stars[i].DecDeg);
                double sep = Sep(hip, bsc);
                Console.WriteLine(k + " " + NavStars.Names[k] + " HR " + stars[i].Hr + " " + stars[i].Name
                    + ": BSC5 vs Hipparcos at J2000 " + sep.ToString("F2", Inv) + "\"");
                if (NavStars.All[k].Hd == AlphaCen1Hd)
                {
                    // BSC5 gives alpha1 Cen (HR 5459) and alpha2 Cen (HR 5460) essentially the same position, while
                    // Hipparcos resolves A and B about 19" apart (I/239 HIP 71683 / 71681). The BSC5 place is a
                    // system position, not component A's, so it is checked against its companion entry instead.
                    BrightStar b = Array.Find(stars, x => x.Hd == AlphaCen2Hd);
                    double pair = Sep(Vec3d.FromSpherical(b.RaDeg, b.DecDeg), bsc);
                    Console.WriteLine("   alpha Cen: BSC5 HR " + stars[i].Hr + " vs HR " + b.Hr + " " + pair.ToString("F2", Inv) + "\" apart");
                    Assert.That(pair, Is.LessThanOrEqualTo(CrossCatalogToleranceArcsec));
                    continue;
                }
                if (sep > worst) { worst = sep; worstName = NavStars.Names[k]; }
                Assert.That(sep, Is.LessThanOrEqualTo(CrossCatalogToleranceArcsec), NavStars.Names[k]);
            }
            Console.WriteLine("worst BSC5 vs Hipparcos J2000 separation: " + worst.ToString("F2", Inv) + "\" (" + worstName + ")");
        }
    }
}
