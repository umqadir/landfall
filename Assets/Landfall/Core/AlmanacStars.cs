namespace Landfall.Core
{
    public static partial class Almanac
    {
        /// <summary>
        /// SHA and Dec of navigational star <paramref name="index"/> (0 = Polaris, 1..57 = Almanac number):
        /// geocentric apparent place, true equator and equinox of date, degrees. SHA = 360° − RA, in [0, 360).
        /// </summary>
        public static void Star(int index, double ut, out double sha, out double dec)
        {
            StarEpoch e = StarEpoch.At(ut);
            Star(index, in e, out sha, out dec);
        }

        /// <summary>As <see cref="Star(int, double, out double, out double)"/>, reusing a precomputed epoch.</summary>
        public static void Star(int index, in StarEpoch epoch, out double sha, out double dec)
        {
            Vec3d v = StarPlace.ApparentOfDate(in NavStars.All[index], in epoch);
            v.ToSpherical(out double ra, out dec);
            sha = Angles.Norm360(360.0 - ra);
        }
    }
}
