using System;

namespace Landfall.Core
{
    /// <summary>
    /// Rounding as the Nautical Almanac prints its daily pages: angles to 0.1′ ("The tabular accuracy is 0.1′
    /// throughout", Explanation sec. 2), symmetric about zero (a southern Dec is printed as S with rounded minutes).
    /// </summary>
    public static class AlmanacRounding
    {
        /// <summary>Rounds `x` to a multiple of `step`, halves away from zero.</summary>
        public static double Round(double x, double step) => Math.Round(x / step, MidpointRounding.AwayFromZero) * step;

        /// <summary>Rounds a value (e.g. arcminutes, magnitude) to 0.1.</summary>
        public static double Tenth(double x) => Math.Round(x * 10.0, MidpointRounding.AwayFromZero) / 10.0;

        /// <summary>A GHA or SHA in degrees with its minutes rounded to 0.1′, normalised to [0, 360).</summary>
        public static double Gha(double deg) => Angles.Norm360(Math.Round(deg * 600.0, MidpointRounding.AwayFromZero) / 600.0);

        /// <summary>A declination in degrees with its minutes rounded to 0.1′ (symmetric about zero).</summary>
        public static double Dec(double deg) => Math.Round(deg * 600.0, MidpointRounding.AwayFromZero) / 600.0;
    }
}
