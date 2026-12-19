namespace Landfall.Core
{
    /// <summary>Double-precision 3x3 matrix, row-major; Mul applies it to a column vector.</summary>
    public readonly struct Mat3d
    {
        /// <summary>Row 0, column 0.</summary>
        public readonly double M00;
        /// <summary>Row 0, column 1.</summary>
        public readonly double M01;
        /// <summary>Row 0, column 2.</summary>
        public readonly double M02;
        /// <summary>Row 1, column 0.</summary>
        public readonly double M10;
        /// <summary>Row 1, column 1.</summary>
        public readonly double M11;
        /// <summary>Row 1, column 2.</summary>
        public readonly double M12;
        /// <summary>Row 2, column 0.</summary>
        public readonly double M20;
        /// <summary>Row 2, column 1.</summary>
        public readonly double M21;
        /// <summary>Row 2, column 2.</summary>
        public readonly double M22;

        /// <summary>Creates a matrix from its elements in row-major order.</summary>
        public Mat3d(double m00, double m01, double m02,
                     double m10, double m11, double m12,
                     double m20, double m21, double m22)
        {
            M00 = m00; M01 = m01; M02 = m02;
            M10 = m10; M11 = m11; M12 = m12;
            M20 = m20; M21 = m21; M22 = m22;
        }

        /// <summary>The identity matrix.</summary>
        public static Mat3d Identity => new Mat3d(1, 0, 0, 0, 1, 0, 0, 0, 1);

        /// <summary>Matrix times column vector.</summary>
        public Vec3d Mul(in Vec3d v) => new Vec3d(
            M00 * v.X + M01 * v.Y + M02 * v.Z,
            M10 * v.X + M11 * v.Y + M12 * v.Z,
            M20 * v.X + M21 * v.Y + M22 * v.Z);

        /// <summary>Matrix product a·b (b is applied first).</summary>
        public static Mat3d operator *(Mat3d a, Mat3d b) => new Mat3d(
            a.M00 * b.M00 + a.M01 * b.M10 + a.M02 * b.M20,
            a.M00 * b.M01 + a.M01 * b.M11 + a.M02 * b.M21,
            a.M00 * b.M02 + a.M01 * b.M12 + a.M02 * b.M22,
            a.M10 * b.M00 + a.M11 * b.M10 + a.M12 * b.M20,
            a.M10 * b.M01 + a.M11 * b.M11 + a.M12 * b.M21,
            a.M10 * b.M02 + a.M11 * b.M12 + a.M12 * b.M22,
            a.M20 * b.M00 + a.M21 * b.M10 + a.M22 * b.M20,
            a.M20 * b.M01 + a.M21 * b.M11 + a.M22 * b.M21,
            a.M20 * b.M02 + a.M21 * b.M12 + a.M22 * b.M22);

        /// <summary>Transpose (the inverse of a rotation).</summary>
        public Mat3d Transposed => new Mat3d(M00, M10, M20, M01, M11, M21, M02, M12, M22);

        /// <summary>Determinant.</summary>
        public double Determinant =>
            M00 * (M11 * M22 - M12 * M21)
            - M01 * (M10 * M22 - M12 * M20)
            + M02 * (M10 * M21 - M11 * M20);

        /// <summary>Writes the nine elements row-major into dst9[0..8] as floats.</summary>
        public void CopyTo(float[] dst9)
        {
            dst9[0] = (float)M00; dst9[1] = (float)M01; dst9[2] = (float)M02;
            dst9[3] = (float)M10; dst9[4] = (float)M11; dst9[5] = (float)M12;
            dst9[6] = (float)M20; dst9[7] = (float)M21; dst9[8] = (float)M22;
        }

        /// <summary>Writes the nine elements row-major into dst9[0..8].</summary>
        public void CopyTo(double[] dst9)
        {
            dst9[0] = M00; dst9[1] = M01; dst9[2] = M02;
            dst9[3] = M10; dst9[4] = M11; dst9[5] = M12;
            dst9[6] = M20; dst9[7] = M21; dst9[8] = M22;
        }

        /// <summary>Active right-handed rotation by deg about +X (Y toward Z for positive deg).</summary>
        public static Mat3d RotX(double deg)
        {
            double c = Angles.Cosd(deg), s = Angles.Sind(deg);
            return new Mat3d(1, 0, 0, 0, c, -s, 0, s, c);
        }

        /// <summary>Active right-handed rotation by deg about +Y (Z toward X for positive deg).</summary>
        public static Mat3d RotY(double deg)
        {
            double c = Angles.Cosd(deg), s = Angles.Sind(deg);
            return new Mat3d(c, 0, s, 0, 1, 0, -s, 0, c);
        }

        /// <summary>Active right-handed rotation by deg about +Z (X toward Y for positive deg).</summary>
        public static Mat3d RotZ(double deg)
        {
            double c = Angles.Cosd(deg), s = Angles.Sind(deg);
            return new Mat3d(c, -s, 0, s, c, 0, 0, 0, 1);
        }
    }
}
