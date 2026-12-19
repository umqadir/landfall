using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Landfall.Play
{
    /// <summary>
    /// Printed-ink line geometry for the sheet (graticule, border ticks, scale bar, coastlines) as expanded lines:
    /// each vertex carries its centre-line point and miter normal in paper metres, and the SheetInk shader pushes it
    /// out by the half width plus a view-dependent anti-aliasing margin and computes coverage analytically from the
    /// cross-line distance. Mesh space: paper x → local X, paper y → local Z.
    /// </summary>
    sealed class SheetInkMesh
    {
        readonly List<Vector3> m_Pos = new List<Vector3>();
        readonly List<Vector4> m_Uv0 = new List<Vector4>();   // miter normal x, y; side ±1; half width
        readonly List<Vector4> m_Uv1 = new List<Vector4>();   // alpha; clip to map (0/1); end side (−1 start, +1 end, 0 none); length
        readonly List<Color> m_Col = new List<Color>();        // linear ink colour
        readonly List<int> m_Idx = new List<int>();
        double[] m_Nx = new double[64], m_Ny = new double[64];

        public int VertexCount => m_Pos.Count;

        public void Clear()
        {
            m_Pos.Clear(); m_Uv0.Clear(); m_Uv1.Clear(); m_Col.Clear(); m_Idx.Clear();
        }

        /// <summary>A straight stroke with anti-aliased square ends.</summary>
        public void Segment(double x0, double y0, double x1, double y1, float halfWidth, Color linearInk, float alpha, bool clip)
        {
            double dx = x1 - x0, dy = y1 - y0, len = System.Math.Sqrt(dx * dx + dy * dy);
            if (len < 1e-9 || alpha <= 0.002f) return;
            float nx = (float)(-dy / len), ny = (float)(dx / len);
            int b = m_Pos.Count;
            float L = (float)len;
            for (int e = 0; e < 2; e++)
            {
                double x = e == 0 ? x0 : x1, y = e == 0 ? y0 : y1;
                for (int s = -1; s <= 1; s += 2)
                {
                    m_Pos.Add(new Vector3((float)x, 0f, (float)y));
                    m_Uv0.Add(new Vector4(nx, ny, s, halfWidth));
                    m_Uv1.Add(new Vector4(alpha, clip ? 1f : 0f, e == 0 ? -1f : 1f, L));
                    m_Col.Add(linearInk);
                }
            }
            m_Idx.Add(b); m_Idx.Add(b + 2); m_Idx.Add(b + 1);
            m_Idx.Add(b + 1); m_Idx.Add(b + 2); m_Idx.Add(b + 3);
        }

        /// <summary>An open polyline with mitred joins (no end caps).</summary>
        public void Polyline(double[] xs, double[] ys, int count, float halfWidth, Color linearInk, float alpha, bool clip)
        {
            if (count < 2 || alpha <= 0.002f) return;
            if (m_Nx.Length < count) { m_Nx = new double[count * 2]; m_Ny = new double[count * 2]; }
            // Segment normals.
            for (int i = 0; i < count - 1; i++)
            {
                double dx = xs[i + 1] - xs[i], dy = ys[i + 1] - ys[i], l = System.Math.Sqrt(dx * dx + dy * dy);
                if (l < 1e-12) { m_Nx[i] = i > 0 ? m_Nx[i - 1] : 0; m_Ny[i] = i > 0 ? m_Ny[i - 1] : 1; }
                else { m_Nx[i] = -dy / l; m_Ny[i] = dx / l; }
            }
            int b = m_Pos.Count;
            for (int i = 0; i < count; i++)
            {
                double mx, my;
                if (i == 0) { mx = m_Nx[0]; my = m_Ny[0]; }
                else if (i == count - 1) { mx = m_Nx[i - 1]; my = m_Ny[i - 1]; }
                else
                {
                    double ax = m_Nx[i - 1], ay = m_Ny[i - 1], bx = m_Nx[i], by = m_Ny[i];
                    double dot = ax * bx + ay * by;
                    double f = 1.0 / System.Math.Max(1.0 + dot, 0.25);  // miter length 1/cos(half turn), limited
                    mx = (ax + bx) * f; my = (ay + by) * f;
                }
                for (int s = -1; s <= 1; s += 2)
                {
                    m_Pos.Add(new Vector3((float)xs[i], 0f, (float)ys[i]));
                    m_Uv0.Add(new Vector4((float)mx, (float)my, s, halfWidth));
                    m_Uv1.Add(new Vector4(alpha, clip ? 1f : 0f, 0f, 0f));
                    m_Col.Add(linearInk);
                }
            }
            for (int i = 0; i < count - 1; i++)
            {
                int v = b + 2 * i;
                m_Idx.Add(v); m_Idx.Add(v + 2); m_Idx.Add(v + 1);
                m_Idx.Add(v + 1); m_Idx.Add(v + 2); m_Idx.Add(v + 3);
            }
        }

        public void Apply(Mesh mesh, Bounds bounds)
        {
            mesh.Clear();
            mesh.indexFormat = m_Pos.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(m_Pos);
            mesh.SetUVs(0, m_Uv0);
            mesh.SetUVs(1, m_Uv1);
            mesh.SetColors(m_Col);
            mesh.SetTriangles(m_Idx, 0, false);
            mesh.bounds = bounds;
        }
    }
}
