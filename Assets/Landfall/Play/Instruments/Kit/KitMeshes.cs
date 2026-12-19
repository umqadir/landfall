using System;
using System.Collections.Generic;
using UnityEngine;

namespace Landfall.Play
{
    /// <summary>
    /// Small procedural mesh builders for code-built parts (scales, bench shapes, simple turned parts). Meshes carry
    /// normals and vertex colours (red = ambient occlusion, white unless an <c>ao</c> function is given); no UVs.
    /// </summary>
    public static class KitMeshes
    {
        /// <summary>
        /// A lathe-turned solid about local +Y. <paramref name="profile"/> lists (radius, y) from the bottom pole to the
        /// top pole; a radius of 0 makes a pole. Bevel corners in the profile (small arcs) for smooth light catching.
        /// <paramref name="radiusScale"/> (angle rad, y) multiplies the radius, e.g. for knurling;
        /// <paramref name="ao"/> (angle rad, y) gives the occlusion stored in vertex colour red.
        /// </summary>
        public static Mesh Lathe(IReadOnlyList<Vector2> profile, int segments, Func<float, float, float> radiusScale = null,
            Func<float, float, float> ao = null, string name = "Lathe")
        {
            if (profile == null || profile.Count < 2) throw new ArgumentException("profile needs at least two points", nameof(profile));
            if (segments < 3) throw new ArgumentOutOfRangeException(nameof(segments));
            var verts = new List<Vector3>();
            var cols = new List<Color32>();
            var ringStart = new int[profile.Count];
            var isPole = new bool[profile.Count];
            for (int i = 0; i < profile.Count; i++)
            {
                var p = profile[i];
                ringStart[i] = verts.Count;
                isPole[i] = p.x <= 0f;
                int n = isPole[i] ? 1 : segments;
                for (int j = 0; j < n; j++)
                {
                    float a = j * Mathf.PI * 2f / segments;
                    float r = isPole[i] ? 0f : p.x * (radiusScale?.Invoke(a, p.y) ?? 1f);
                    verts.Add(new Vector3(r * Mathf.Cos(a), p.y, r * Mathf.Sin(a)));
                    byte o = (byte)Mathf.RoundToInt(255f * Mathf.Clamp01(ao?.Invoke(a, p.y) ?? 1f));
                    cols.Add(new Color32(o, o, o, 255));
                }
            }
            var tris = new List<int>();
            for (int i = 0; i + 1 < profile.Count; i++)
            {
                for (int j = 0; j < segments; j++)
                {
                    int j1 = (j + 1) % segments;
                    int a = isPole[i] ? ringStart[i] : ringStart[i] + j;
                    int b = isPole[i] ? ringStart[i] : ringStart[i] + j1;
                    int c = isPole[i + 1] ? ringStart[i + 1] : ringStart[i + 1] + j;
                    int d = isPole[i + 1] ? ringStart[i + 1] : ringStart[i + 1] + j1;
                    if (!(isPole[i] && isPole[i + 1]))
                    {
                        if (c != d) { tris.Add(a); tris.Add(c); tris.Add(d); }
                        if (a != b) { tris.Add(a); tris.Add(d); tris.Add(b); }
                    }
                }
            }
            return Finish(name, verts, cols, tris, recalcNormals: true);
        }

        /// <summary>Profile points of a quarter-circle fillet from <paramref name="from"/> to <paramref name="to"/>
        /// around <paramref name="centre"/> (all (radius, y)), excluding the first point.</summary>
        public static IEnumerable<Vector2> Arc(Vector2 centre, Vector2 from, Vector2 to, int steps)
        {
            float a0 = Mathf.Atan2(from.y - centre.y, from.x - centre.x);
            float a1 = Mathf.Atan2(to.y - centre.y, to.x - centre.x);
            float r = (from - centre).magnitude;
            for (int k = 1; k <= steps; k++)
            {
                float a = Mathf.Lerp(a0, a1, k / (float)steps);
                yield return centre + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
            }
        }

        /// <summary>Profile of a cylinder of <paramref name="radius"/> and <paramref name="height"/> standing on y = 0 with
        /// rounded edges of <paramref name="bevel"/>.</summary>
        public static List<Vector2> CylinderProfile(float radius, float height, float bevel, int bevelSteps = 4)
        {
            var p = new List<Vector2> { new Vector2(0f, 0f), new Vector2(radius - bevel, 0f) };
            p.AddRange(Arc(new Vector2(radius - bevel, bevel), new Vector2(radius - bevel, 0f), new Vector2(radius, bevel), bevelSteps));
            p.Add(new Vector2(radius, height - bevel));
            p.AddRange(Arc(new Vector2(radius - bevel, height - bevel), new Vector2(radius, height - bevel), new Vector2(radius - bevel, height), bevelSteps));
            p.Add(new Vector2(0f, height));
            return p;
        }

        /// <summary>A UV-free sphere of <paramref name="radius"/> centred on the origin.</summary>
        public static Mesh Sphere(float radius, int segments = 48, string name = "Sphere")
        {
            int rings = segments / 2;
            var p = new List<Vector2>();
            for (int i = 0; i <= rings; i++)
            {
                float a = -Mathf.PI * 0.5f + Mathf.PI * i / rings;
                p.Add(new Vector2(i == 0 || i == rings ? 0f : Mathf.Cos(a) * radius, Mathf.Sin(a) * radius));
            }
            return Lathe(p, segments, name: name);
        }

        /// <summary>A box of <paramref name="size"/> centred on the origin with every edge and corner rounded to
        /// <paramref name="radius"/>; <paramref name="steps"/> segments per rounded edge.</summary>
        public static Mesh RoundedBox(Vector3 size, float radius, int steps = 4, string name = "RoundedBox")
        {
            var half = size * 0.5f;
            radius = Mathf.Min(radius, Mathf.Min(half.x, Mathf.Min(half.y, half.z)));
            var inner = half - Vector3.one * radius;
            List<float> Coords(float h, float inr)
            {
                var c = new List<float>();
                for (int k = 0; k <= steps; k++) c.Add(-inr - radius * Mathf.Cos(k * Mathf.PI * 0.5f / steps));
                if (inr > 1e-6f) c.Add(0f);
                for (int k = steps; k >= 0; k--) c.Add(inr + radius * Mathf.Cos(k * Mathf.PI * 0.5f / steps));
                return c;
            }
            var cx = Coords(half.x, inner.x);
            var cy = Coords(half.y, inner.y);
            var cz = Coords(half.z, inner.z);
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var tris = new List<int>();
            // Six faces: (axis of normal, sign, u axis list, v axis list).
            void Face(int axis, float sign)
            {
                int ua = (axis + 1) % 3, va = (axis + 2) % 3;
                var us = ua == 0 ? cx : ua == 1 ? cy : cz;
                var vs = va == 0 ? cx : va == 1 ? cy : cz;
                int start = verts.Count;
                for (int i = 0; i < us.Count; i++)
                for (int j = 0; j < vs.Count; j++)
                {
                    var q = Vector3.zero;
                    q[axis] = sign * half[axis];
                    q[ua] = us[i];
                    q[va] = vs[j];
                    var c = new Vector3(Mathf.Clamp(q.x, -inner.x, inner.x), Mathf.Clamp(q.y, -inner.y, inner.y), Mathf.Clamp(q.z, -inner.z, inner.z));
                    var n = (q - c).normalized;
                    verts.Add(c + n * radius);
                    norms.Add(n);
                }
                int nv = vs.Count;
                for (int i = 0; i + 1 < us.Count; i++)
                for (int j = 0; j + 1 < nv; j++)
                {
                    int a = start + i * nv + j, b = a + 1, c = a + nv, d = c + 1;
                    if (sign < 0) { tris.Add(a); tris.Add(b); tris.Add(d); tris.Add(a); tris.Add(d); tris.Add(c); }
                    else { tris.Add(a); tris.Add(d); tris.Add(b); tris.Add(a); tris.Add(c); tris.Add(d); }
                }
            }
            for (int axis = 0; axis < 3; axis++) { Face(axis, 1f); Face(axis, -1f); }
            var cols = new List<Color32>(verts.Count);
            for (int i = 0; i < verts.Count; i++) cols.Add(new Color32(255, 255, 255, 255));
            var mesh = Finish(name, verts, cols, tris, recalcNormals: false);
            mesh.SetNormals(norms);
            return mesh;
        }

        static Mesh Finish(string name, List<Vector3> verts, List<Color32> cols, List<int> tris, bool recalcNormals)
        {
            var mesh = new Mesh { name = name };
            if (verts.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(verts);
            if (cols != null) mesh.SetColors(cols);
            mesh.SetTriangles(tris, 0);
            if (recalcNormals) mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>A copy of <paramref name="source"/> without a vertex colour stream (positions, normals, triangles).</summary>
        public static Mesh WithoutColors(Mesh source)
        {
            var m = new Mesh { name = source.name + " (no colours)", indexFormat = source.indexFormat };
            m.SetVertices(source.vertices);
            m.SetNormals(source.normals);
            m.SetTriangles(source.triangles, 0);
            m.RecalculateBounds();
            return m;
        }

        /// <summary>A GameObject with a MeshFilter and MeshRenderer (no shadows, no probes) under parent.</summary>
        public static MeshRenderer CreateRenderer(string name, Transform parent, Mesh mesh, Material material)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            return r;
        }
    }
}
