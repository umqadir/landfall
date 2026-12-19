using System;
using Landfall.Core;
using UnityEngine;

namespace Landfall.Sky
{
    /// <summary>
    /// Sextant shades as densities (log10 of the attenuation). Shade numbers run 0 .. Count - 1; 0 is no shade and
    /// out-of-range numbers clamp. The index shades sit in the reflected path, the horizon shades in the direct path.
    /// </summary>
    public static class ScopeShades
    {
        public const int IndexShadeCount = 5;
        public const int HorizonShadeCount = 4;

        static readonly double[] s_Index = { 0.0, 1.0, 2.5, 4.0, 5.5 };
        static readonly double[] s_Horizon = { 0.0, 0.6, 1.5, 2.5 };

        public static double IndexDensity(int shade) => s_Index[Mathf.Clamp(shade, 0, IndexShadeCount - 1)];
        public static double HorizonDensity(int shade) => s_Horizon[Mathf.Clamp(shade, 0, HorizonShadeCount - 1)];
    }

    /// <summary>
    /// Double-precision geometry of the scope (no Unity state). Bases are (right, up, forward) unit vectors in world
    /// space; image right = telescope +X, image up = telescope +Y, line of sight = telescope +Z.
    /// </summary>
    static class ScopeMath
    {
        /// <summary>Mirror loss of a whole-horizon horizon mirror: each path carries half the light.</summary>
        public const float MirrorPathGain = 0.5f;
        /// <summary>Point-source gain of the telescope net of the mirror, magnitudes (negative = brighter).</summary>
        public const float ScopeStarMagOffset = -2f;
        /// <summary>Minimum star footprint in render-texture pixels.</summary>
        public const float MinStarFootprintPx = 2.2f;

        /// <summary>Telescope basis from a rotation: the columns of its matrix (q * right, q * up, q * forward),
        /// evaluated in double and re-orthonormalised.</summary>
        public static void Basis(Quaternion q, out Vec3d right, out Vec3d up, out Vec3d forward)
        {
            double x = q.x, y = q.y, z = q.z, w = q.w;
            double n = x * x + y * y + z * z + w * w;
            double s = n > 0 ? 2.0 / n : 0.0;
            forward = new Vec3d(s * (x * z + w * y), s * (y * z - w * x), 1 - s * (x * x + y * y));
            up = new Vec3d(s * (x * y - w * z), 1 - s * (x * x + z * z), s * (y * z + w * x));
            Orthonormalise(ref forward, ref up, out right);
        }

        /// <summary>
        /// Telescope basis from the debug angles: yaw clockwise from north (+Z) toward east (+X), pitch up, roll about
        /// the line of sight with positive roll turning the frame's up toward its right (clockwise as the observer
        /// sees it).
        /// </summary>
        public static void Basis(double yawDeg, double pitchDeg, double rollDeg, out Vec3d right, out Vec3d up, out Vec3d forward)
        {
            double sy = Angles.Sind(yawDeg), cy = Angles.Cosd(yawDeg);
            double sp = Angles.Sind(pitchDeg), cp = Angles.Cosd(pitchDeg);
            double sr = Angles.Sind(rollDeg), cr = Angles.Cosd(rollDeg);
            forward = new Vec3d(sy * cp, sp, cy * cp);
            var up0 = new Vec3d(-sy * sp, cp, -cy * sp);
            var right0 = new Vec3d(cy, 0, -sy);
            up = up0 * cr + right0 * sr;
            right = right0 * cr - up0 * sr;
        }

        /// <summary>
        /// The reflected view's basis: the direct basis rotated by Core's Sextant.ReflectedViewRotation about the frame
        /// normal Cross(forward, up) (algebraic cross; it is -right). That turns the line of sight toward up by the
        /// angle, so a body higher than the direct line of sight by the angle is centred. A proper rotation: the
        /// reflected image is not mirrored.
        /// </summary>
        public static void Reflected(double opticalAngleDeg, in Vec3d right, in Vec3d up, in Vec3d forward,
            out Vec3d rRight, out Vec3d rUp, out Vec3d rForward)
        {
            Mat3d m = Sextant.ReflectedViewRotation(opticalAngleDeg, 0.0, Sextant.FrameNormal(forward, up));
            rRight = m.Mul(right);
            rUp = m.Mul(up);
            rForward = m.Mul(forward);
        }

        /// <summary>Unity world-to-camera matrix (camera space: +X right, +Y up, -Z forward) for a basis and eye.</summary>
        public static Matrix4x4 WorldToCamera(in Vec3d right, in Vec3d up, in Vec3d forward, Vector3 eye)
        {
            var e = new Vec3d(eye.x, eye.y, eye.z);
            var m = new Matrix4x4();
            m.m00 = (float)right.X; m.m01 = (float)right.Y; m.m02 = (float)right.Z; m.m03 = (float)-Vec3d.Dot(right, e);
            m.m10 = (float)up.X; m.m11 = (float)up.Y; m.m12 = (float)up.Z; m.m13 = (float)-Vec3d.Dot(up, e);
            m.m20 = (float)-forward.X; m.m21 = (float)-forward.Y; m.m22 = (float)-forward.Z; m.m23 = (float)Vec3d.Dot(forward, e);
            m.m33 = 1f;
            return m;
        }

        public static Quaternion Rotation(in Vec3d up, in Vec3d forward) =>
            Quaternion.LookRotation(new Vector3((float)forward.X, (float)forward.Y, (float)forward.Z),
                new Vector3((float)up.X, (float)up.Y, (float)up.Z));

        /// <summary>Optics of one path: half the light (whole-horizon mirror) times the shade's transmission; point
        /// sources get the telescope's gain net of the mirror, dimmed by the shade.</summary>
        public static SkyCameraParams PathParams(double shadeDensity) => new SkyCameraParams
        {
            PathGain = MirrorPathGain * (float)Math.Pow(10.0, -shadeDensity),
            StarMagOffset = ScopeStarMagOffset + 2.5f * (float)shadeDensity,
            IsScope = true,
            MinStarFootprintPx = MinStarFootprintPx,
        };

        /// <summary>Pixels per radian of tangent-plane offset for a square image of the given true field.</summary>
        public static double PixelsPerTangent(int resolution, double trueFieldDeg) =>
            0.5 * resolution / Math.Tan(0.5 * trueFieldDeg * Angles.DegToRad);

        static void Orthonormalise(ref Vec3d forward, ref Vec3d up, out Vec3d right)
        {
            forward = forward.Normalized;
            up = (up - forward * Vec3d.Dot(up, forward)).Normalized;
            // Unity is left-handed: right = up x forward with the algebraic cross product.
            right = Vec3d.Cross(up, forward);
        }
    }
}
