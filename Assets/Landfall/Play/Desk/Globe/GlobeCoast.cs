using System.Collections.Generic;
using Landfall.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace Landfall.Play
{
    /// <summary>Builds the coastline line meshes for <c>GlobeLines.shader</c>: four vertices per segment carrying both
    /// endpoints as earth-frame unit vectors, a side and an end sign; the vertex shader places and widens them.</summary>
    static class GlobeCoast
    {
        /// <summary>Line mesh of every polyline in <paramref name="set"/>, or of those whose bounds come within
        /// <paramref name="capRadiusDeg"/> of (<paramref name="capLatDeg"/>, <paramref name="capLonDeg"/>) when a cap is
        /// given. Returns null when there is nothing to draw.</summary>
        public static Mesh Build(CoastlineSet set, string name, double capLatDeg = 0, double capLonDeg = 0, double capRadiusDeg = 360)
        {
            if (set == null || set.PolylineCount == 0) return null;
            var pos = new List<Vector3>();
            var other = new List<Vector4>();
            var ends = new List<Vector2>();
            var idx = new List<int>();
            var cap = EqualAltitudeCircle.ToVector(capLatDeg, capLonDeg);
            double cosCap = capRadiusDeg >= 180 ? -2 : Angles.Cosd(capRadiusDeg);
            var ev = new List<Vector3>();
            for (int p = 0; p < set.PolylineCount; p++)
            {
                if (capRadiusDeg < 180 && !BoundsNearCap(set, p, capLatDeg, capLonDeg, capRadiusDeg)) continue;
                int s = set.Start[p], e = set.Start[p + 1];
                if (e - s < 2) continue;
                ev.Clear();
                for (int i = s; i < e; i++)
                {
                    var v = EqualAltitudeCircle.ToVector(set.LatDeg[i], set.LonDeg[i]);
                    ev.Add(new Vector3((float)v.X, (float)v.Y, (float)v.Z));
                }
                int n = ev.Count;
                int segs = set.Closed[p] ? n : n - 1;
                for (int k = 0; k < segs; k++)
                {
                    Vector3 a = ev[k], b = ev[(k + 1) % n];
                    if (cosCap > -1.5 && Vector3.Dot(a, Vec(cap)) < cosCap && Vector3.Dot(b, Vec(cap)) < cosCap) continue;
                    int at = pos.Count;
                    pos.Add(a); other.Add(new Vector4(b.x, b.y, b.z, 1)); ends.Add(new Vector2(1, 0));
                    pos.Add(a); other.Add(new Vector4(b.x, b.y, b.z, -1)); ends.Add(new Vector2(1, 0));
                    pos.Add(b); other.Add(new Vector4(a.x, a.y, a.z, -1)); ends.Add(new Vector2(-1, 0));
                    pos.Add(b); other.Add(new Vector4(a.x, a.y, a.z, 1)); ends.Add(new Vector2(-1, 0));
                    idx.Add(at); idx.Add(at + 1); idx.Add(at + 2);
                    idx.Add(at); idx.Add(at + 2); idx.Add(at + 3);
                }
            }
            if (pos.Count == 0) return null;
            var mesh = new Mesh { name = name, indexFormat = pos.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(pos);
            mesh.SetUVs(0, other);
            mesh.SetUVs(1, ends);
            mesh.SetTriangles(idx, 0, false);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 2.2f);
            return mesh;
        }

        static Vector3 Vec(in Vec3d v) => new Vector3((float)v.X, (float)v.Y, (float)v.Z);

        // Conservative: the polyline's lat/lon box against the cap's own lat range and (unless it reaches a pole) its
        // longitude half-width.
        static bool BoundsNearCap(CoastlineSet set, int p, double lat, double lon, double r)
        {
            float minLat = set.Bounds[4 * p], minLon = set.Bounds[4 * p + 1], maxLat = set.Bounds[4 * p + 2], maxLon = set.Bounds[4 * p + 3];
            if (maxLat < lat - r || minLat > lat + r) return false;
            if (lat + r >= 90 || lat - r <= -90) return true;
            double half = Angles.Asind(Angles.Sind(r) / Angles.Cosd(lat)) + 1e-6;
            if (double.IsNaN(half) || half >= 180) return true;
            // Longitude interval [lon - half, lon + half] against [minLon, maxLon], modulo 360.
            for (int w = -1; w <= 1; w++)
            {
                double lo = lon - half + 360 * w, hi = lon + half + 360 * w;
                if (hi >= minLon && lo <= maxLon) return true;
            }
            return false;
        }
    }
}
