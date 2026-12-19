using System;

namespace Landfall.Core
{
    /// <summary>Double-precision 3-vector.</summary>
    public readonly struct Vec3d
    {
        /// <summary>X component.</summary>
        public readonly double X;

        /// <summary>Y component.</summary>
        public readonly double Y;

        /// <summary>Z component.</summary>
        public readonly double Z;

        /// <summary>Creates a vector from its components.</summary>
        public Vec3d(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        /// <summary>Dot product.</summary>
        public static double Dot(in Vec3d a, in Vec3d b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

        /// <summary>Cross product a × b.</summary>
        public static Vec3d Cross(in Vec3d a, in Vec3d b) =>
            new Vec3d(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

        /// <summary>Euclidean length.</summary>
        public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);

        /// <summary>Unit vector in the same direction (zero vector stays zero).</summary>
        public Vec3d Normalized
        {
            get
            {
                double len = Length;
                return len > 0.0 ? new Vec3d(X / len, Y / len, Z / len) : this;
            }
        }

        /// <summary>Vector sum.</summary>
        public static Vec3d operator +(Vec3d a, Vec3d b) => new Vec3d(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

        /// <summary>Vector difference.</summary>
        public static Vec3d operator -(Vec3d a, Vec3d b) => new Vec3d(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

        /// <summary>Negation.</summary>
        public static Vec3d operator -(Vec3d a) => new Vec3d(-a.X, -a.Y, -a.Z);

        /// <summary>Scalar multiple.</summary>
        public static Vec3d operator *(Vec3d a, double s) => new Vec3d(a.X * s, a.Y * s, a.Z * s);

        /// <summary>Scalar multiple.</summary>
        public static Vec3d operator *(double s, Vec3d a) => new Vec3d(a.X * s, a.Y * s, a.Z * s);

        /// <summary>Unit vector from longitude (from +X toward +Y) and latitude (toward +Z), in degrees.</summary>
        public static Vec3d FromSpherical(double lonDeg, double latDeg)
        {
            double cl = Angles.Cosd(latDeg);
            return new Vec3d(cl * Angles.Cosd(lonDeg), cl * Angles.Sind(lonDeg), Angles.Sind(latDeg));
        }

        /// <summary>Longitude in [0, 360) and latitude in [-90, 90] of this direction, in degrees.</summary>
        public void ToSpherical(out double lonDeg, out double latDeg)
        {
            lonDeg = Angles.Norm360(Angles.Atan2d(Y, X));
            latDeg = Angles.Atan2d(Z, Math.Sqrt(X * X + Y * Y));
        }
    }
}
