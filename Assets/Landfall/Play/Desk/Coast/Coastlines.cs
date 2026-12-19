using System;
using System.Collections.Generic;
using UnityEngine;

namespace Landfall.Play
{
    public enum CoastDetail { Coarse, Medium, Fine }   // Natural Earth 1:110m, 1:50m, 1:10m

    /// <summary>
    /// One level of baked Natural Earth coastline (v5.1.2) as polylines in degrees (east-positive longitude).
    /// Polylines never cross the antimeridian: lines that reach it end there, so consumers can draw segment by
    /// segment without a wrap-around stroke. A vertex on the antimeridian is +180 on the eastern side of its line
    /// and -179.99998 (the float just above -180) on the western side. No segment spans more than 1 degree of
    /// latitude or longitude (longer source segments are subdivided along the same plate carree line), so
    /// segments can be drawn as chords on a globe.
    /// </summary>
    public sealed class CoastlineSet
    {
        public int PolylineCount;
        public int[] Start;        // PolylineCount + 1 entries; vertex i of polyline p is at index Start[p] + i
        public float[] LatDeg;     // per vertex
        public float[] LonDeg;     // per vertex, (-180, 180]
        public float[] Bounds;     // per polyline: minLat, minLon, maxLat, maxLon
        public bool[] Closed;      // per polyline: last vertex joins the first

        /// <summary>Which level this is.</summary>
        public CoastDetail Detail;
        /// <summary>Total vertex count (= Start[PolylineCount]).</summary>
        public int VertexCount => Start[PolylineCount];

        /// <summary>Segments in polyline <paramref name="p"/>: vertex count, minus one when open.</summary>
        public int SegmentCount(int p) => Start[p + 1] - Start[p] - (Closed[p] ? 0 : 1);

        /// <summary>
        /// Global vertex index of the end of segment <paramref name="k"/> of polyline <paramref name="p"/>. Segment k
        /// starts at Start[p] + k and ends at the next vertex, or at Start[p] for the closing segment of a closed polyline.
        /// </summary>
        public int SegmentEnd(int p, int k) => Start[p] + k + 1 < Start[p + 1] ? Start[p] + k + 1 : Start[p];

        internal CoastIndex Index;
    }

    /// <summary>
    /// A run of consecutive segments of one polyline returned by <see cref="Coastlines.Query"/>: segments
    /// FirstSegment .. FirstSegment + SegmentCount - 1 of polyline Polyline (see <see cref="CoastlineSet.SegmentEnd"/>).
    /// </summary>
    public struct CoastSpan : IEquatable<CoastSpan>
    {
        public int Polyline;
        public int FirstSegment;
        public int SegmentCount;

        public CoastSpan(int polyline, int firstSegment, int segmentCount)
        {
            Polyline = polyline; FirstSegment = firstSegment; SegmentCount = segmentCount;
        }

        public bool Equals(CoastSpan o) => Polyline == o.Polyline && FirstSegment == o.FirstSegment && SegmentCount == o.SegmentCount;
        public override bool Equals(object obj) => obj is CoastSpan o && Equals(o);
        public override int GetHashCode() => (Polyline * 397 ^ FirstSegment) * 397 ^ SegmentCount;
        public override string ToString() => $"p{Polyline}[{FirstSegment}+{SegmentCount}]";
    }

    /// <summary>
    /// Loads the baked Natural Earth coastline assets under Data/Desk/Resources/Desk (Coast110m, Coast50m,
    /// Coast10m .bytes; source, version, hashes and licence in NaturalEarth_SOURCE.txt beside them).
    /// Main thread only; results are cached for the session.
    /// </summary>
    public static partial class Coastlines
    {
        static readonly CoastlineSet[] Cache = new CoastlineSet[3];

        /// <summary>Cached coastline polylines for <paramref name="detail"/>. Throws if the asset is missing or malformed.</summary>
        public static CoastlineSet Load(CoastDetail detail)
        {
            int i = (int)detail;
            if (Cache[i] != null) return Cache[i];
            string name = detail switch { CoastDetail.Coarse => "Coast110m", CoastDetail.Medium => "Coast50m", _ => "Coast10m" };
            var asset = Resources.Load<TextAsset>("Desk/" + name);
            if (asset == null) throw new InvalidOperationException($"Coastlines: Resources/Desk/{name}.bytes not found");
            var set = Parse(asset.bytes, name);
            set.Detail = detail;
            Resources.UnloadAsset(asset);
            return Cache[i] = set;
        }

        /// <summary>
        /// Appends to <paramref name="results"/> (cleared first) every run of segments whose latitude/longitude bounding box
        /// intersects the box [minLat, maxLat] x [minLon, maxLon] (edges inclusive), ordered by polyline then segment, each
        /// segment once. When minLon &gt; maxLon the box wraps across the antimeridian (e.g. 179 .. -179). Uses a 1-degree
        /// cell grid built on first call, so a +/-30 nautical mile box on the Fine level costs a few thousand segment tests.
        /// </summary>
        public static void Query(CoastDetail detail, double minLat, double minLon, double maxLat, double maxLon, List<CoastSpan> results)
        {
            results.Clear();
            var set = Load(detail);
            set.Index ??= new CoastIndex(set);
            set.Index.Query(minLat, minLon, maxLat, maxLon, results);
        }

        static CoastlineSet Parse(byte[] b, string name)
        {
            if (b.Length < 20 || b[0] != 'L' || b[1] != 'F' || b[2] != 'C' || b[3] != 'O' || BitConverter.ToInt32(b, 4) != 1)
                throw new InvalidOperationException($"Coastlines: {name} has an unknown format");
            int pc = BitConverter.ToInt32(b, 12), vc = BitConverter.ToInt32(b, 16);
            int o = 20;
            var set = new CoastlineSet
            {
                PolylineCount = pc,
                Start = new int[pc + 1],
                Closed = new bool[pc],
                LatDeg = new float[vc],
                LonDeg = new float[vc],
                Bounds = new float[pc * 4],
            };
            Buffer.BlockCopy(b, o, set.Start, 0, (pc + 1) * 4); o += (pc + 1) * 4;
            for (int p = 0; p < pc; p++) set.Closed[p] = b[o + p] != 0;
            o += (pc + 3) / 4 * 4;
            Buffer.BlockCopy(b, o, set.LatDeg, 0, vc * 4); o += vc * 4;
            Buffer.BlockCopy(b, o, set.LonDeg, 0, vc * 4); o += vc * 4;
            if (o != b.Length || set.Start[pc] != vc) throw new InvalidOperationException($"Coastlines: {name} is truncated or corrupt");
            for (int p = 0; p < pc; p++)
            {
                float a = 90, c = 180, d = -90, e = -180;
                for (int v = set.Start[p]; v < set.Start[p + 1]; v++)
                {
                    float la = set.LatDeg[v], lo = set.LonDeg[v];
                    if (la < a) a = la; if (la > d) d = la;
                    if (lo < c) c = lo; if (lo > e) e = lo;
                }
                set.Bounds[4 * p] = a; set.Bounds[4 * p + 1] = c; set.Bounds[4 * p + 2] = d; set.Bounds[4 * p + 3] = e;
            }
            return set;
        }
    }

    /// <summary>1-degree cell grid over a CoastlineSet: per cell, runs of consecutive segments (global start vertex, count).</summary>
    sealed class CoastIndex
    {
        const int Rows = 180, Cols = 360;
        readonly CoastlineSet set;
        readonly int[] segPolyline;      // per global vertex: polyline owning the segment that starts there
        readonly int[] cellStart;        // Rows * Cols + 1
        readonly int[] runFirst, runCount;
        readonly List<int> scratch = new List<int>(4096);

        public CoastIndex(CoastlineSet s)
        {
            set = s;
            segPolyline = new int[s.VertexCount];
            var cells = new List<int>(s.VertexCount);
            var firsts = new List<int>(s.VertexCount);
            var counts = new List<int>(s.VertexCount);
            var open = new Dictionary<int, int>();   // cell -> index of its run that ends at the current segment
            for (int p = 0; p < s.PolylineCount; p++)
            {
                open.Clear();
                int n = s.SegmentCount(p);
                for (int k = 0; k < n; k++)
                {
                    int a = s.Start[p] + k, b = s.SegmentEnd(p, k);
                    segPolyline[a] = p;
                    int r0 = Row(Math.Min(s.LatDeg[a], s.LatDeg[b])), r1 = Row(Math.Max(s.LatDeg[a], s.LatDeg[b]));
                    int c0 = Col(Math.Min(s.LonDeg[a], s.LonDeg[b])), c1 = Col(Math.Max(s.LonDeg[a], s.LonDeg[b]));
                    for (int r = r0; r <= r1; r++)
                    for (int c = c0; c <= c1; c++)
                    {
                        int cell = r * Cols + c;
                        if (open.TryGetValue(cell, out int run) && firsts[run] + counts[run] == a) { counts[run]++; continue; }
                        open[cell] = cells.Count;
                        cells.Add(cell); firsts.Add(a); counts.Add(1);
                    }
                }
            }
            // Counting sort of runs by cell.
            cellStart = new int[Rows * Cols + 1];
            foreach (int c in cells) cellStart[c + 1]++;
            for (int i = 0; i < Rows * Cols; i++) cellStart[i + 1] += cellStart[i];
            runFirst = new int[cells.Count];
            runCount = new int[cells.Count];
            var fill = (int[])cellStart.Clone();
            for (int i = 0; i < cells.Count; i++)
            {
                int at = fill[cells[i]]++;
                runFirst[at] = firsts[i]; runCount[at] = counts[i];
            }
        }

        static int Row(double lat) => Math.Clamp((int)Math.Floor(lat + 90), 0, Rows - 1);
        static int Col(double lon) => Math.Clamp((int)Math.Floor(lon + 180), 0, Cols - 1);

        public void Query(double minLat, double minLon, double maxLat, double maxLon, List<CoastSpan> results)
        {
            scratch.Clear();
            if (minLat > maxLat) return;
            if (minLon > maxLon)
            {
                Collect(minLat, minLon, maxLat, 180);
                Collect(minLat, -180, maxLat, maxLon);
            }
            else Collect(minLat, minLon, maxLat, maxLon);
            scratch.Sort();
            int last = -1;
            foreach (int a in scratch)
            {
                if (a == last) continue;
                last = a;
                int p = segPolyline[a], k = a - set.Start[p];
                int n = results.Count;
                if (n > 0 && results[n - 1].Polyline == p && results[n - 1].FirstSegment + results[n - 1].SegmentCount == k)
                {
                    var span = results[n - 1]; span.SegmentCount++; results[n - 1] = span;
                }
                else results.Add(new CoastSpan(p, k, 1));
            }
        }

        void Collect(double minLat, double minLon, double maxLat, double maxLon)
        {
            int r0 = Row(minLat), r1 = Row(maxLat), c0 = Col(minLon), c1 = Col(maxLon);
            for (int r = r0; r <= r1; r++)
            for (int c = c0; c <= c1; c++)
            {
                int cell = r * Cols + c;
                for (int i = cellStart[cell]; i < cellStart[cell + 1]; i++)
                {
                    int p = segPolyline[runFirst[i]];
                    for (int a = runFirst[i]; a < runFirst[i] + runCount[i]; a++)
                    {
                        int b = set.SegmentEnd(p, a - set.Start[p]);
                        float la = set.LatDeg[a], lb = set.LatDeg[b], oa = set.LonDeg[a], ob = set.LonDeg[b];
                        if (Math.Max(la, lb) < minLat || Math.Min(la, lb) > maxLat) continue;
                        if (Math.Max(oa, ob) < minLon || Math.Min(oa, ob) > maxLon) continue;
                        scratch.Add(a);
                    }
                }
            }
        }
    }
}
