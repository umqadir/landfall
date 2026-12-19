namespace Landfall.Core
{
    /// <summary>
    /// Sky brightness phase from the true altitude of the Sun's centre. Limits from The Nautical Almanac 2019,
    /// Explanation (p. 257): sunrise/sunset with 16′ semi-diameter and 34′
    /// horizontal refraction (centre at −50′), civil twilight at zenith distance 96° (−6°), nautical at 102° (−12°);
    /// astronomical twilight at −18° from USNO Circular 171 (reference/raw/visibility/usno_circ171_excerpts.txt).
    /// Each limit belongs to the brighter phase.
    /// </summary>
    public enum TwilightPhase
    {
        /// <summary>Sun's centre at or above −0°50′ (upper limb on or above the visible horizon).</summary>
        Day,
        /// <summary>Between −0°50′ and −6°: horizon sharp, brightest stars appear.</summary>
        Civil,
        /// <summary>Between −6° and −12°: stars and horizon both usable at the bright end.</summary>
        Nautical,
        /// <summary>Between −12° and −18°.</summary>
        Astronomical,
        /// <summary>Below −18°.</summary>
        Night,
    }
}
