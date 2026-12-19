using System;

namespace Landfall.Core
{
    /// <summary>
    /// Micrometer-drum sextant: reading decomposition, index error, and the optics of the reflected view.
    ///
    /// Reading layout: the arc is engraved in whole degrees, the micrometer drum in minutes 0..59, the vernier in
    /// tenths of a minute 0..9. reading = arc + (drum + vernier/10)/60 degrees, with drum and vernier never negative.
    /// "Off the arc" (a reading below 0 deg) therefore shows the arc index between the 0 and -1 marks: arc = -1 and the
    /// drum counts up from there, e.g. -0 deg 02.3' reads arc -1, drum 57, vernier 7 (-1 deg + 57.7').
    ///
    /// Axes: vectors are in whatever frame the caller uses (e.g. the Unity horizon frame, left-handed, +X east, +Y up,
    /// +Z north). Every rotation here is defined algebraically, like <see cref="Mat3d.RotX"/>: R(n, a) v =
    /// v cos a + (n x v) sin a + n (n.v)(1 - cos a) with the algebraic cross product <see cref="Vec3d.Cross"/>.
    /// The frame normal is built from the line of sight and the "up" direction of the arc with
    /// <see cref="FrameNormal"/> = Cross(lineOfSight, up); then R(n, a) turns the line of sight toward up by a for any
    /// handedness of the frame, because the same algebra is used throughout.
    /// </summary>
    public static class Sextant
    {
        /// <summary>Splits a reading (degrees) into arc degrees, drum minutes 0..59 and vernier tenths 0..9 (rounded to 0.1').</summary>
        public static void Decompose(double readingDeg, out int arcDeg, out int drumMinutes, out int vernierTenths)
        {
            long tenths = (long)Math.Round(readingDeg * 600.0, MidpointRounding.AwayFromZero);
            long arc = tenths >= 0 ? tenths / 600 : -((-tenths + 599) / 600); // floor division
            long rem = tenths - arc * 600; // 0..599
            arcDeg = (int)arc;
            drumMinutes = (int)(rem / 10);
            vernierTenths = (int)(rem % 10);
        }

        /// <summary>Reading in degrees from arc degrees, drum minutes and vernier tenths (inverse of <see cref="Decompose"/>).</summary>
        public static double Compose(int arcDeg, int drumMinutes, double vernierTenths) =>
            arcDeg + (drumMinutes + vernierTenths / 10.0) / 60.0;

        /// <summary>
        /// Index error, arcminutes, from the reading taken with the direct and reflected horizons in line:
        /// the instrument then reads IE (positive on the arc, negative off the arc).
        /// </summary>
        public static double IndexErrorFromZeroReading(double readingDeg) => readingDeg * 60.0;

        /// <summary>What the instrument reads for a true angle, given its index error (it reads high by IE).</summary>
        public static double ReadingForAngle(double trueAngleDeg, double indexErrorArcmin) =>
            trueAngleDeg + indexErrorArcmin / 60.0;

        /// <summary>The true angle measured by a reading, given the index error: reading - IE.</summary>
        public static double AngleFromReading(double readingDeg, double indexErrorArcmin) =>
            readingDeg - indexErrorArcmin / 60.0;

        /// <summary>Unit frame normal from the line of sight and the direction in which the arc measures (up for altitudes).</summary>
        public static Vec3d FrameNormal(Vec3d lineOfSight, Vec3d up) => Vec3d.Cross(lineOfSight, up).Normalized;

        /// <summary>
        /// Rotation of the reflected view: the direct view rotated about the frame normal by
        /// (arm angle - index error). The matrix maps a viewing direction d seen in the horizon mirror to the world
        /// direction whose light arrives along d: source = M d. With frameNormal from <see cref="FrameNormal"/>,
        /// a positive angle brings an object that is higher by that angle down onto the horizon.
        /// </summary>
        public static Mat3d ReflectedViewRotation(double armAngleDeg, double indexErrorDeg, Vec3d frameNormal) =>
            AxisAngle(frameNormal.Normalized, armAngleDeg - indexErrorDeg);

        /// <summary>Reflection in a plane mirror with unit normal n: I - 2 n n^T.</summary>
        public static Mat3d Reflection(Vec3d n)
        {
            Vec3d u = n.Normalized;
            return new Mat3d(
                1 - 2 * u.X * u.X, -2 * u.X * u.Y, -2 * u.X * u.Z,
                -2 * u.Y * u.X, 1 - 2 * u.Y * u.Y, -2 * u.Y * u.Z,
                -2 * u.Z * u.X, -2 * u.Z * u.Y, 1 - 2 * u.Z * u.Z);
        }

        /// <summary>
        /// The two-mirror physics: light from the source reflects first off the index mirror (normal n1), then off the
        /// horizon mirror (normal n2) into the eye. Propagation p_out = Ref(n2) Ref(n1) p_in; viewing directions are the
        /// negatives of propagation directions and reflections are involutions, so source = Ref(n1) Ref(n2) d.
        /// The product of two reflections is a rotation about n2 x n1 by twice the angle between the mirrors; the tests
        /// show it equals <see cref="ReflectedViewRotation"/> when the index mirror is turned by (arm - IE)/2 from parallel.
        /// </summary>
        public static Mat3d MirrorPairRotation(Vec3d indexMirrorNormal, Vec3d horizonMirrorNormal) =>
            Reflection(indexMirrorNormal) * Reflection(horizonMirrorNormal);

        /// <summary>Algebraic rotation by deg about unit axis n (Rodrigues), consistent with <see cref="Mat3d.RotX"/>.</summary>
        public static Mat3d AxisAngle(Vec3d n, double deg)
        {
            double c = Angles.Cosd(deg), s = Angles.Sind(deg), t = 1.0 - c;
            double x = n.X, y = n.Y, z = n.Z;
            return new Mat3d(
                t * x * x + c, t * x * y - s * z, t * x * z + s * y,
                t * x * y + s * z, t * y * y + c, t * y * z - s * x,
                t * x * z - s * y, t * y * z + s * x, t * z * z + c);
        }
    }
}
