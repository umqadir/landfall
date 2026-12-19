using System;
using Landfall.Core;

namespace Landfall.Sky
{
    /// <summary>
    /// Exposure model: how an eye adapted to the present sky would see it. The adaptation luminance is Core's zenith
    /// sky luminance (Visibility.SkyLuminanceCdM2: Sun, Moon and night sky, USNO Circular 171 + Patat 2006 + Crumey
    /// 2014). The zenith is then shown at a display value (SkyTone input) that falls slowly with adaptation luminance:
    /// x = Key (L / LRef)^Slope, so an adapted eye sees a bright day sky, a luminous civil twilight, a dim nautical one
    /// and a near-black night with a faint sky, never grey mush. Exposure = x / L is smooth and decreases as L rises,
    /// so it is monotone in Sun altitude. Key, LRef and Slope are rendering choices, not published values.
    /// </summary>
    static class SkyExposure
    {
        /// <summary>SkyTone input for a zenith of LRef cd/m2 (a clear day sky).</summary>
        public const double Key = 0.30;
        public const double LRef = 3000.0;
        /// <summary>Display value grows as L^Slope: 0.25 spans 0.30 at 3000 cd/m2 to about 0.005 at the night sky.</summary>
        public const double Slope = 0.25;

        /// <summary>Fills inputs.Exposure when the source left it NaN.</summary>
        public static void Resolve(ref SkyInputs inputs)
        {
            if (!float.IsNaN(inputs.Exposure)) return;
            double sun = inputs.Sun.Present ? inputs.Sun.AltTrueDeg : -90.0;
            bool moon = inputs.Moon.Present;
            double l = Visibility.SkyLuminanceCdM2(sun, moon ? inputs.Moon.AltTrueDeg : -90.0, moon ? inputs.Moon.IlluminatedFraction : 0.0);
            inputs.Exposure = (float)ForLuminance(l);
        }

        public static double ForLuminance(double adaptationCdM2)
        {
            double l = Math.Max(adaptationCdM2, 1e-6);
            return Key * Math.Pow(l / LRef, Slope) / l;
        }
    }
}
