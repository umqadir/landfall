using System;

namespace Landfall.Core
{
    /// <summary>Angle helpers; all angles in degrees unless the name says otherwise.</summary>
    public static class Angles
    {
        /// <summary>Radians per degree.</summary>
        public const double DegToRad = Math.PI / 180.0;

        /// <summary>Degrees per radian.</summary>
        public const double RadToDeg = 180.0 / Math.PI;

        /// <summary>Normalises an angle to [0, 360).</summary>
        public static double Norm360(double deg)
        {
            double r = deg % 360.0;
            if (r < 0.0) r += 360.0;
            if (r >= 360.0) r -= 360.0;
            return r;
        }

        /// <summary>Normalises an angle to (-180, 180].</summary>
        public static double Norm180(double deg)
        {
            double r = Norm360(deg);
            return r > 180.0 ? r - 360.0 : r;
        }

        /// <summary>Sine of an angle in degrees.</summary>
        public static double Sind(double deg) => Math.Sin(deg * DegToRad);

        /// <summary>Cosine of an angle in degrees.</summary>
        public static double Cosd(double deg) => Math.Cos(deg * DegToRad);

        /// <summary>Tangent of an angle in degrees.</summary>
        public static double Tand(double deg) => Math.Tan(deg * DegToRad);

        /// <summary>Arcsine in degrees; the argument is clamped to [-1, 1].</summary>
        public static double Asind(double x) => Math.Asin(Clamp1(x)) * RadToDeg;

        /// <summary>Arccosine in degrees; the argument is clamped to [-1, 1].</summary>
        public static double Acosd(double x) => Math.Acos(Clamp1(x)) * RadToDeg;

        /// <summary>Two-argument arctangent in degrees, range (-180, 180].</summary>
        public static double Atan2d(double y, double x) => Math.Atan2(y, x) * RadToDeg;

        /// <summary>Converts arcminutes to degrees.</summary>
        public static double ArcminToDeg(double arcmin) => arcmin / 60.0;

        /// <summary>Converts degrees to arcminutes.</summary>
        public static double DegToArcmin(double deg) => deg * 60.0;

        static double Clamp1(double x) => x > 1.0 ? 1.0 : (x < -1.0 ? -1.0 : x);
    }
}
