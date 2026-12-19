using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Landfall.Play
{
    /// <summary>Procedural meshes for the globe and its stand: the glass shell, turned (lathe) parts, swept tubes and the
    /// pin's pennant. Pure geometry; winding is fixed from the intended normals so every face is front-facing outward.</summary>
    static class GlobeMeshes
    {
        sealed class Builder
        {
            public readonly List<Vector3> V = new List<Vector3>();
            public readonly List<Vector3> N = new List<Vector3>();
            public readonly List<int> T = new List<int>();

            public int Add(Vector3 v, Vector3 n) { V.Add(v); N.Add(n); return V.Count - 1; }

            // Triangle with its winding chosen so Unity's face normal agrees with the vertex normals.
            public void Tri(int a, int b, int c)
            {
                var face = Vector3.Cross(V[b] - V[a], V[c] - V[a]);
                if (Vector3.Dot(face, N[a] + N[b] + N[c]) >= 0) { T.Add(a); T.Add(b); T.Add(c); }
                else { T.Add(a); T.Add(c); T.Add(b); }
            }

            public void Quad(int a, int b, int c, int d) { Tri(a, b, c); Tri(a, c, d); }

            public Mesh Build(string name)
            {
                var m = new Mesh { name = name };
                if (V.Count > 65000) m.indexFormat = IndexFormat.UInt32;
                m.SetVertices(V);
                m.SetNormals(N);
                m.SetTriangles(T, 0);
                m.RecalculateBounds();
                return m;
            }
        }

        /// <summary>UV-less sphere that encloses a sphere of <paramref name="radius"/> (vertices pushed out so the flat
        /// facets never cut inside it; the glass shader ray-traces the true surface).</summary>
        public static Mesh Shell(float radius, int lonSegments = 96, int latSegments = 48)
        {
            var b = new Builder();
            float grow = 1f / Mathf.Cos(Mathf.PI / latSegments) / Mathf.Cos(Mathf.PI / lonSegments);
            for (int j = 0; j <= latSegments; j++)
            {
                float th = Mathf.PI * j / latSegments;
                for (int i = 0; i <= lonSegments; i++)
                {
                    float ph = 2 * Mathf.PI * i / lonSegments;
                    var n = new Vector3(Mathf.Sin(th) * Mathf.Cos(ph), Mathf.Cos(th), Mathf.Sin(th) * Mathf.Sin(ph));
                    b.Add(n * radius * grow, n);
                }
            }
            int row = lonSegments + 1;
            for (int j = 0; j < latSegments; j++)
            for (int i = 0; i < lonSegments; i++)
            {
                int a = j * row + i;
                if (j > 0) b.Tri(a, a + 1, a + row + 1);
                if (j < latSegments - 1) b.Tri(a, a + row + 1, a + row);
            }
            return b.Build("Globe Shell");
        }

        /// <summary>
        /// Surface of revolution about +Y. <paramref name="profile"/> is (radius, height) pairs; the outward normal is to
        /// the left of the direction of travel in (r, y), so a profile that runs outward across a top face and then down a
        /// side faces out. Joints sharper than <paramref name="creaseDeg"/> get split normals.
        /// </summary>
        public static Mesh Lathe(string name, IList<Vector2> profile, int segments = 96, float creaseDeg = 40f, Vector3 offset = default)
        {
            var b = new Builder();
            int n = profile.Count;
            var segN = new Vector2[n - 1];
            for (int k = 0; k < n - 1; k++)
            {
                var t = (profile[k + 1] - profile[k]).normalized;
                segN[k] = new Vector2(-t.y, t.x);   // left of travel: +y when crossing a top face outward
            }
            float cosCrease = Mathf.Cos(creaseDeg * Mathf.Deg2Rad);
            for (int k = 0; k < n - 1; k++)
            {
                Vector2 n0 = segN[k], n1 = segN[k];
                if (k > 0 && Vector2.Dot(segN[k - 1], segN[k]) > cosCrease) n0 = (segN[k - 1] + segN[k]).normalized;
                if (k < n - 2 && Vector2.Dot(segN[k + 1], segN[k]) > cosCrease) n1 = (segN[k + 1] + segN[k]).normalized;
                int start = b.V.Count;
                for (int i = 0; i <= segments; i++)
                {
                    float ph = 2 * Mathf.PI * i / segments;
                    float c = Mathf.Cos(ph), s = Mathf.Sin(ph);
                    b.Add(offset + new Vector3(profile[k].x * c, profile[k].y, profile[k].x * s), new Vector3(n0.x * c, n0.y, n0.x * s).normalized);
                    b.Add(offset + new Vector3(profile[k + 1].x * c, profile[k + 1].y, profile[k + 1].x * s), new Vector3(n1.x * c, n1.y, n1.x * s).normalized);
                }
                for (int i = 0; i < segments; i++)
                {
                    int a = start + 2 * i;
                    bool degenerate0 = profile[k].x < 1e-6f, degenerate1 = profile[k + 1].x < 1e-6f;
                    if (!degenerate0) b.Tri(a, a + 2, a + 3);
                    if (!degenerate1) b.Tri(a, a + 3, a + 1);
                }
            }
            return b.Build(name);
        }

        /// <summary>Half-circle profile for a ball of radius r (for <see cref="Lathe"/>), from the top pole down.</summary>
        public static List<Vector2> BallProfile(float r, int steps = 16)
        {
            var p = new List<Vector2>();
            for (int i = 0; i <= steps; i++)
            {
                float a = Mathf.PI * i / steps;
                p.Add(new Vector2(r * Mathf.Sin(a), r * Mathf.Cos(a)));
            }
            return p;
        }

        /// <summary>Torus-section profile: a full circle of radius r centred at (cr, cy), for beads and rings.</summary>
        public static List<Vector2> BeadProfile(float cr, float cy, float r, int steps = 20)
        {
            var p = new List<Vector2>();
            for (int i = 0; i <= steps; i++)
            {
                float a = -2 * Mathf.PI * i / steps;                // clockwise in (r, y), so the left of travel is outward
                p.Add(new Vector2(cr + r * Mathf.Cos(a), cy + r * Mathf.Sin(a)));
            }
            return p;
        }

        /// <summary>A tube swept along a Catmull-Rom curve through <paramref name="points"/>, radius tapering from
        /// <paramref name="r0"/> to <paramref name="r1"/>, with rounded ends.</summary>
        public static void Tube(Mesh into, IList<Vector3> points, float r0, float r1, int samplesPerSpan = 12, int sides = 18)
        {
            var path = new List<Vector3>();
            for (int k = 0; k < points.Count - 1; k++)
            {
                Vector3 p0 = points[Mathf.Max(k - 1, 0)], p1 = points[k], p2 = points[k + 1], p3 = points[Mathf.Min(k + 2, points.Count - 1)];
                for (int s = 0; s < samplesPerSpan; s++)
                {
                    float t = s / (float)samplesPerSpan;
                    float t2 = t * t, t3 = t2 * t;
                    path.Add(0.5f * (2 * p1 + (-p0 + p2) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t2 + (-p0 + 3 * p1 - 3 * p2 + p3) * t3));
                }
            }
            path.Add(points[points.Count - 1]);

            var b = new Builder();
            Vector3 prevT = (path[1] - path[0]).normalized;
            Vector3 normal = Vector3.Cross(prevT, Mathf.Abs(prevT.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            int ring = sides + 1;
            for (int k = 0; k < path.Count; k++)
            {
                Vector3 t = (path[Mathf.Min(k + 1, path.Count - 1)] - path[Mathf.Max(k - 1, 0)]).normalized;
                normal = (normal - Vector3.Dot(normal, t) * t).normalized;    // parallel transport
                Vector3 binormal = Vector3.Cross(t, normal);
                float r = Mathf.Lerp(r0, r1, k / (float)(path.Count - 1));
                for (int i = 0; i <= sides; i++)
                {
                    float a = 2 * Mathf.PI * i / sides;
                    var d = normal * Mathf.Cos(a) + binormal * Mathf.Sin(a);
                    b.Add(path[k] + d * r, d);
                }
            }
            for (int k = 0; k < path.Count - 1; k++)
            for (int i = 0; i < sides; i++)
            {
                int a = k * ring + i;
                b.Quad(a, a + 1, a + ring + 1, a + ring);
            }
            Append(into, b);
            // Rounded caps.
            AppendBall(into, path[0], r0, 10);
            AppendBall(into, path[path.Count - 1], r1, 10);
        }

        /// <summary>Appends a ball of radius r at c.</summary>
        public static void AppendBall(Mesh into, Vector3 c, float r, int steps = 14)
        {
            var b = new Builder();
            int lon = steps * 2;
            for (int j = 0; j <= steps; j++)
            {
                float th = Mathf.PI * j / steps;
                for (int i = 0; i <= lon; i++)
                {
                    float ph = 2 * Mathf.PI * i / lon;
                    var n = new Vector3(Mathf.Sin(th) * Mathf.Cos(ph), Mathf.Cos(th), Mathf.Sin(th) * Mathf.Sin(ph));
                    b.Add(c + n * r, n);
                }
            }
            for (int j = 0; j < steps; j++)
            for (int i = 0; i < lon; i++)
            {
                int a = j * (lon + 1) + i;
                if (j > 0) b.Tri(a, a + 1, a + lon + 2);
                if (j < steps - 1) b.Tri(a, a + lon + 2, a + lon + 1);
            }
            Append(into, b);
        }

        /// <summary>Appends a thin flat plate (both faces and its rim) through the given outline (in order), of the given
        /// thickness along <paramref name="normal"/>.</summary>
        public static void AppendPlate(Mesh into, IList<Vector3> outline, Vector3 normal, float thickness)
        {
            var b = new Builder();
            var h = normal.normalized * (thickness * 0.5f);
            int n = outline.Count;
            int top = b.V.Count;
            for (int i = 0; i < n; i++) b.Add(outline[i] + h, normal.normalized);
            int bottom = b.V.Count;
            for (int i = 0; i < n; i++) b.Add(outline[i] - h, -normal.normalized);
            for (int i = 1; i < n - 1; i++) { b.Tri(top, top + i, top + i + 1); b.Tri(bottom, bottom + i, bottom + i + 1); }
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                var edge = outline[j] - outline[i];
                var en = Vector3.Cross(edge, normal).normalized;
                var mid = (outline[i] + outline[j]) * 0.5f;
                var centre = Vector3.zero;
                foreach (var p in outline) centre += p;
                centre /= n;
                if (Vector3.Dot(en, mid - centre) < 0) en = -en;
                int a = b.Add(outline[i] + h, en), c = b.Add(outline[j] + h, en), d = b.Add(outline[j] - h, en), e = b.Add(outline[i] - h, en);
                b.Quad(a, c, d, e);
            }
            Append(into, b);
        }

        static void Append(Mesh into, Builder b)
        {
            var v = new List<Vector3>();
            var nn = new List<Vector3>();
            var t = new List<int>();
            into.GetVertices(v);
            into.GetNormals(nn);
            if (into.vertexCount > 0) into.GetTriangles(t, 0);
            int baseIndex = v.Count;
            v.AddRange(b.V);
            nn.AddRange(b.N);
            foreach (int i in b.T) t.Add(i + baseIndex);
            if (v.Count > 65000) into.indexFormat = IndexFormat.UInt32;
            into.SetVertices(v);
            into.SetNormals(nn);
            into.SetTriangles(t, 0);
            into.RecalculateBounds();
        }

        /// <summary>Merges lathe meshes and others into one (same material).</summary>
        public static void AppendMesh(Mesh into, Mesh other)
        {
            var b = new Builder();
            var v = new List<Vector3>(); other.GetVertices(v);
            var n = new List<Vector3>(); other.GetNormals(n);
            var t = new List<int>(); other.GetTriangles(t, 0);
            b.V.AddRange(v); b.N.AddRange(n); b.T.AddRange(t);
            Append(into, b);
        }
    }
}
