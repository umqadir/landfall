using System;
using System.Collections.Generic;
using Landfall.Play;
using NUnit.Framework;

namespace Landfall.Desk.Tests
{
    public class CoastlineTests
    {
        [TestCase(CoastDetail.Coarse, 5000, 9000)]
        [TestCase(CoastDetail.Medium, 50000, 70000)]
        [TestCase(CoastDetail.Fine, 380000, 430000)]
        public void LevelLoadsWithSaneGeometry(CoastDetail detail, int minVerts, int maxVerts)
        {
            var s = Coastlines.Load(detail);
            Assert.AreSame(s, Coastlines.Load(detail), "cached");
            Assert.That(s.VertexCount, Is.InRange(minVerts, maxVerts));
            Assert.AreEqual(s.PolylineCount + 1, s.Start.Length);
            Assert.AreEqual(4 * s.PolylineCount, s.Bounds.Length);
            for (int v = 0; v < s.VertexCount; v++)
            {
                float la = s.LatDeg[v], lo = s.LonDeg[v];
                if (!(la >= -90f && la <= 90f && lo > -180f && lo <= 180f)) Assert.Fail($"vertex {v} at {la}, {lo}");
            }
            for (int p = 0; p < s.PolylineCount; p++)
            {
                if (s.Start[p + 1] - s.Start[p] < 2) Assert.Fail($"polyline {p} has fewer than 2 vertices");
                for (int k = 0; k < s.SegmentCount(p); k++)
                {
                    int a = s.Start[p] + k, b = s.SegmentEnd(p, k);
                    if (Math.Abs(s.LonDeg[a] - s.LonDeg[b]) > 1.001f || Math.Abs(s.LatDeg[a] - s.LatDeg[b]) > 1.001f)
                        Assert.Fail($"polyline {p} segment {k} spans more than 1 degree");
                }
            }
        }

        [TestCase(CoastDetail.Medium)]
        [TestCase(CoastDetail.Fine)]
        public void GibraltarHasBothShoresAndIsNotMirrored(CoastDetail detail)
        {
            var s = Coastlines.Load(detail);
            bool spain = false, morocco = false, mirrored = false;
            for (int v = 0; v < s.VertexCount; v++)
            {
                float la = s.LatDeg[v], lo = s.LonDeg[v];
                if (lo > -5.8f && lo < -5.4f && la > 36.0f && la < 36.2f) spain = true;     // Tarifa side
                if (lo > -5.8f && lo < -5.4f && la > 35.7f && la < 35.92f) morocco = true;  // Ceuta / Punta Cires side
                if (lo > 5.2f && lo < 6.0f && la > 35.7f && la < 36.3f) mirrored = true;    // inland Algeria: no coast
            }
            Assert.IsTrue(spain, "Spanish shore");
            Assert.IsTrue(morocco, "Moroccan shore");
            Assert.IsFalse(mirrored, "longitude mirrored");
        }

        [TestCase(CoastDetail.Fine, 35.5, -6.5, 36.5, -5.0)]       // Strait of Gibraltar
        [TestCase(CoastDetail.Fine, 50.6, 0.8, 51.4, 2.0)]         // Dover Strait, about +/-30 nm
        [TestCase(CoastDetail.Fine, -17.5, 179.0, -16.0, -179.5)]  // Fiji, box wraps the antimeridian
        [TestCase(CoastDetail.Medium, -45.0, 110.0, -10.0, 155.0)] // Australia
        public void QueryMatchesBruteForce(CoastDetail detail, double minLat, double minLon, double maxLat, double maxLon)
        {
            var got = new List<CoastSpan>();
            Coastlines.Query(detail, minLat, minLon, maxLat, maxLon, got);
            var s = Coastlines.Load(detail);
            var want = new List<CoastSpan>();
            bool wraps = minLon > maxLon;
            for (int p = 0; p < s.PolylineCount; p++)
            for (int k = 0; k < s.SegmentCount(p); k++)
            {
                int a = s.Start[p] + k, b = s.SegmentEnd(p, k);
                double la0 = Math.Min(s.LatDeg[a], s.LatDeg[b]), la1 = Math.Max(s.LatDeg[a], s.LatDeg[b]);
                double lo0 = Math.Min(s.LonDeg[a], s.LonDeg[b]), lo1 = Math.Max(s.LonDeg[a], s.LonDeg[b]);
                bool latHit = la1 >= minLat && la0 <= maxLat;
                bool lonHit = wraps ? lo1 >= minLon || lo0 <= maxLon : lo1 >= minLon && lo0 <= maxLon;
                if (!latHit || !lonHit) continue;
                int n = want.Count;
                if (n > 0 && want[n - 1].Polyline == p && want[n - 1].FirstSegment + want[n - 1].SegmentCount == k)
                    want[n - 1] = new CoastSpan(p, want[n - 1].FirstSegment, want[n - 1].SegmentCount + 1);
                else want.Add(new CoastSpan(p, k, 1));
            }
            Assert.That(want.Count, Is.GreaterThan(0), "box should contain coast");
            CollectionAssert.AreEqual(want, got);
        }
    }
}
