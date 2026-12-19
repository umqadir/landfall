namespace Landfall.Play
{
    /// <summary>
    /// One sight as the plotting sheet draws it, from plain numbers (Core's <c>AltitudeCircle</c> and <c>Lop</c>).
    /// Degrees; longitudes east-positive.
    /// </summary>
    public struct SheetSight
    {
        /// <summary>Short label, the body name.</summary>
        public string Label;
        /// <summary>Index into <see cref="DeskPalette"/>.</summary>
        public int ColourIndex;
        /// <summary>Circle of equal altitude: geographical position and angular radius (90° − Ho).</summary>
        public double GpLatDeg, GpLonDeg, RadiusDeg;
        /// <summary>Assumed position, true azimuth of the body from it, and intercept (nautical miles, + toward).</summary>
        public double ApLatDeg, ApLonDeg, ZnDeg, InterceptNm;
        /// <summary>Foot of the intercept and the two ends of the drawn line of position (Core <c>Lop.EndPoints</c>).</summary>
        public double FootLatDeg, FootLonDeg, Lop1LatDeg, Lop1LonDeg, Lop2LatDeg, Lop2LonDeg;
    }
}
