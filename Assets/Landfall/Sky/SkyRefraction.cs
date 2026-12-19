using Landfall.Core;
using UnityEngine;

namespace Landfall.Sky
{
    /// <summary>
    /// Float port of the refraction functions in Shaders/Sky/SkyCommon.hlsl, line for line. The shader and this
    /// class must change together: SkyAgreementTests holds this port to Core within 0.02′.
    /// </summary>
    static class SkyRefraction
    {
        public const float JoinDeg = (float)Corrections.RefractionJoinAltDeg;
        const float Pi = 3.14159265358979f;

        /// <summary>R0 (deg) and dR0/dH at the join, computed once in double from the printed formula.</summary>
        public static readonly float JoinR0, JoinSlope;

        static SkyRefraction()
        {
            double h = Corrections.RefractionJoinAltDeg, d = h + 4.32;
            double a = (h + 7.32 / d) * System.Math.PI / 180.0, s = System.Math.Sin(a), c = System.Math.Cos(a);
            JoinR0 = (float)(0.0167 * c / s);
            JoinSlope = (float)(-0.0167 / (s * s) * (1.0 - 7.32 / (d * d)) * System.Math.PI / 180.0);
        }

        public static void R0(float h, out float r0, out float slope)
        {
            if (h >= JoinDeg)
            {
                float d = h + 4.32f;
                float a = (h + 7.32f / d) * (Pi / 180f);
                float s = Mathf.Sin(a), c = Mathf.Cos(a);
                r0 = 0.0167f * c / s;
                slope = -0.0167f / (s * s) * (1f - 7.32f / (d * d)) * (Pi / 180f);
            }
            else
            {
                float e = Mathf.Exp(h - JoinDeg);
                r0 = JoinR0 - JoinSlope * (1f - e);
                slope = JoinSlope * e;
            }
        }

        public static float TrueAltDeg(float apparentAltDeg, float f)
        {
            R0(apparentAltDeg, out float r0, out _);
            return apparentAltDeg - f * r0;
        }

        public static float ApparentAltDeg(float trueAltDeg, float f)
        {
            R0(trueAltDeg, out float r0, out float slope);
            float h = trueAltDeg + f * r0;
            for (int i = 0; i < 4; i++)
            {
                R0(h, out r0, out slope);
                h -= (h - f * r0 - trueAltDeg) / (1f - f * slope);
            }
            return h;
        }

        public static float AltDeg(Vector3 dir) =>
            Mathf.Atan2(dir.y, Mathf.Sqrt(dir.x * dir.x + dir.z * dir.z)) * (180f / Pi);

        public static Vector3 Lift(Vector3 dir, float liftDeg)
        {
            float horiz = Mathf.Sqrt(dir.x * dir.x + dir.z * dir.z);
            if (horiz < 1e-6f) return dir;
            var up = new Vector3(-dir.x * dir.y / horiz, horiz, -dir.z * dir.y / horiz);
            float r = liftDeg * (Pi / 180f);
            return dir * Mathf.Cos(r) + up * Mathf.Sin(r);
        }

        public static Vector3 ApparentDir(Vector3 dirTrue, float f)
        {
            float t = AltDeg(dirTrue);
            return Lift(dirTrue, ApparentAltDeg(t, f) - t);
        }
    }
}
