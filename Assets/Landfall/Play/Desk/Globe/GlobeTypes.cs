using UnityEngine;

namespace Landfall.Play
{
    /// <summary>How a GP dot is drawn: stars and planets as luminous points (planets with a crisp edge), the Sun as a
    /// ring with a centre point, the Moon as a crescent.</summary>
    public enum GlobeDotKind : byte { Star, Planet, Sun, Moon }

    /// <summary>One geographical position shown on the globe.</summary>
    public struct GlobeDot
    {
        /// <summary>Caller's key, reported back by <see cref="Globe.DotTouched"/> and <see cref="Globe.DotHovered"/>,
        /// and matched by <see cref="Globe.Highlight"/>. Must be unique and not -1.</summary>
        public int Key;
        /// <summary>Label shown on hover or highlight, a few words at most.</summary>
        public string Name;
        /// <summary>GP latitude (= declination), degrees north-positive.</summary>
        public double LatDeg;
        /// <summary>GP longitude (= -GHA), degrees east-positive.</summary>
        public double LonDeg;
        /// <summary>Visual magnitude; brighter (smaller) values draw brighter and slightly larger dots.</summary>
        public float Magnitude;
        public GlobeDotKind Kind;

        public GlobeDot(int key, string name, double latDeg, double lonDeg, float magnitude, GlobeDotKind kind)
        {
            Key = key; Name = name; LatDeg = latDeg; LonDeg = lonDeg; Magnitude = magnitude; Kind = kind;
        }
    }

    /// <summary>A circle of equal altitude drawn on the globe: centre at a GP, angular radius 90° − altitude.</summary>
    public struct GlobeCircle
    {
        public double GpLatDeg, GpLonDeg;
        /// <summary>Angular radius in degrees, 0 to 180.</summary>
        public double RadiusDeg;
        /// <summary>Line colour (alpha is ignored).</summary>
        public Color Color;
        /// <summary>0 to 1: line brightness (1 = a fresh sight; lower for older ones).</summary>
        public float Strength;

        public GlobeCircle(double gpLatDeg, double gpLonDeg, double radiusDeg, Color color, float strength = 1f)
        {
            GpLatDeg = gpLatDeg; GpLonDeg = gpLonDeg; RadiusDeg = radiusDeg; Color = color; Strength = strength;
        }
    }
}
