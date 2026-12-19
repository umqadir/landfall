using System.Collections.Generic;
using UnityEngine;

namespace Landfall.Editor.Trailer
{
    /// <summary>
    /// A smooth path through timed keys: cubic Hermite with Catmull-Rom tangents, at rest at the first and last key and
    /// at keys marked <c>hold</c>. Values are Vector3 (positions, or yaw/pitch/roll in degrees).
    /// </summary>
    public sealed class Path3
    {
        readonly List<float> m_T = new List<float>();
        readonly List<Vector3> m_V = new List<Vector3>();
        readonly List<bool> m_Hold = new List<bool>();

        public Path3 Key(float t, Vector3 v, bool hold = false)
        {
            m_T.Add(t);
            m_V.Add(v);
            m_Hold.Add(hold);
            return this;
        }

        public Path3 Key(float t, float x, float y, float z, bool hold = false) => Key(t, new Vector3(x, y, z), hold);

        public Path3 Clone()
        {
            var p = new Path3();
            for (int i = 0; i < m_T.Count; i++) p.Key(m_T[i], m_V[i], m_Hold[i]);
            return p;
        }

        public int Count => m_T.Count;
        public float End => m_T.Count > 0 ? m_T[m_T.Count - 1] : 0f;

        Vector3 Tangent(int i)
        {
            if (i == 0 || i == m_T.Count - 1 || m_Hold[i]) return Vector3.zero;
            return (m_V[i + 1] - m_V[i - 1]) / (m_T[i + 1] - m_T[i - 1]);
        }

        public Vector3 At(float t)
        {
            int n = m_T.Count;
            if (n == 0) return Vector3.zero;
            if (t <= m_T[0]) return m_V[0];
            if (t >= m_T[n - 1]) return m_V[n - 1];
            int i = 0;
            while (t > m_T[i + 1]) i++;
            float dt = m_T[i + 1] - m_T[i];
            float s = (t - m_T[i]) / dt;
            float s2 = s * s, s3 = s2 * s;
            float h00 = 2f * s3 - 3f * s2 + 1f, h10 = s3 - 2f * s2 + s, h01 = -2f * s3 + 3f * s2, h11 = s3 - s2;
            return h00 * m_V[i] + h10 * dt * Tangent(i) + h01 * m_V[i + 1] + h11 * dt * Tangent(i + 1);
        }
    }

    /// <summary>Easing and the small involuntary motion of a hand or a head.</summary>
    public static class Motion
    {
        public static float Smooth(float x)
        {
            x = Mathf.Clamp01(x);
            return x * x * x * (x * (6f * x - 15f) + 10f);
        }

        /// <summary>Smoothstep from 0 at t0 to 1 at t1.</summary>
        public static float Ramp(float t, float t0, float t1) => Smooth((t - t0) / (t1 - t0));

        /// <summary>Slow, irregular drift in [-1, 1] per component: three incommensurate sines per axis.</summary>
        public static Vector3 Drift(int seed, float t, float speed = 1f)
        {
            var v = Vector3.zero;
            for (int axis = 0; axis < 3; axis++)
            {
                float s = 0f;
                for (int k = 0; k < 3; k++)
                {
                    uint h = (uint)(seed * 73856093 ^ axis * 19349663 ^ k * 83492791);
                    h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
                    float phase = (h & 0xffff) / 65535f * 6.2831853f;
                    float freq = speed * (0.13f + 0.11f * k + 0.017f * axis) * (1f + 0.07f * ((h >> 16) & 7));
                    s += Mathf.Sin(t * freq * 6.2831853f + phase) / (1f + k);
                }
                v[axis] = s / 1.83f;
            }
            return v;
        }

        /// <summary>Rotation from yaw (clockwise from +Z), pitch (up positive) and roll (degrees).</summary>
        public static Quaternion Euler(Vector3 yawPitchRoll) => Quaternion.Euler(-yawPitchRoll.y, yawPitchRoll.x, yawPitchRoll.z);

        /// <summary>Yaw and pitch (degrees) of a direction.</summary>
        public static Vector2 YawPitch(Vector3 d)
        {
            d.Normalize();
            return new Vector2(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, Mathf.Asin(Mathf.Clamp(d.y, -1f, 1f)) * Mathf.Rad2Deg);
        }

        /// <summary>Yaw, pitch and roll whose rotation looks along d.</summary>
        public static Vector3 Look(Vector3 d, float roll = 0f)
        {
            var yp = YawPitch(d);
            return new Vector3(yp.x, yp.y, roll);
        }
    }
}
