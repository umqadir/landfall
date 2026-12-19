using System;
using Landfall.Core;
using Landfall.Play;
using NUnit.Framework;
using UnityEngine;

namespace Landfall.Desk.Tests
{
    /// <summary>
    /// What the plot shader draws, checked against Core: points sampled along the float primitives actually sent
    /// to the shader are mapped back to latitude/longitude and compared with Core's line of position and circle.
    /// The shader's own float distance at each sample is added to the error, so float conditioning is covered.
    /// </summary>
    public class SheetPlotTests
    {
        static readonly float[] Zooms = { 0f, 0.25f, 0.5f, 0.75f, 1f };
        PlottingSheet m_Sheet;
        SheetDemo.Result m_Demo;

        [SetUp]
        public void SetUp()
        {
            m_Sheet = PlottingSheet.Create(null, null);
            m_Demo = SheetDemo.Build(40.0, -40.0, SheetDemo.DefaultUtc);
            m_Sheet.SetDr(40.0, -40.0);
            m_Sheet.SetSights(m_Demo.Sights);
            m_Sheet.SetFix(m_Demo.Fix.LatDeg, m_Demo.Fix.LonDeg);
            m_Sheet.SetView(40.0, -40.0);
        }

        [TearDown]
        public void TearDown()
        {
            if (m_Sheet != null) UnityEngine.Object.DestroyImmediate(m_Sheet.gameObject);
        }

        static double AngleRad(Vec3d a, Vec3d b) => Math.Atan2(Vec3d.Cross(a, b).Length, Vec3d.Dot(a, b));

        [Test]
        public void DemoFixIsNearTruth()
        {
            Assert.That(m_Demo.Sights.Count, Is.EqualTo(3));
            Assert.That(m_Demo.Fix.Converged, Is.True);
            var fix = SheetProjection.ToVector(m_Demo.Fix.LatDeg, m_Demo.Fix.LonDeg);
            var truth = SheetProjection.ToVector(m_Demo.TrueLatDeg, m_Demo.TrueLonDeg);
            double nm = AngleRad(fix, truth) * Angles.RadToDeg * 60.0;
            TestContext.WriteLine($"demo stars: {m_Demo.Sights[0].Label}, {m_Demo.Sights[1].Label}, {m_Demo.Sights[2].Label}; fix {nm:F4} nm from truth");
            Assert.That(nm, Is.LessThan(0.1));
        }

        [Test]
        public void DrawnLopsLieOnCoresLopsAtEveryZoom()
        {
            double worstNm = 0, worstFloat = 0;
            foreach (float z in Zooms)
            {
                m_Sheet.Zoom = z;
                double metresPerNm = m_Sheet.View.MetresPerNm;
                for (int i = 0; i < m_Demo.Sights.Count; i++)
                {
                    Lop lop = m_Demo.Lops[i];
                    lop.EndPoints(SheetDemo.LopHalfLengthNm, out double a1, out double o1, out double a2, out double o2);
                    Vec3d e1 = SheetProjection.ToVector(a1, o1), e2 = SheetProjection.ToVector(a2, o2);
                    Vec3d pole = Vec3d.Cross(e1, e2).Normalized;
                    double span = AngleRad(e1, e2);

                    SheetPlotCurve drawn = m_Sheet.GetSightPrimitives(i).Lop;
                    SheetCurve c = drawn.ToCurve();
                    const int n = 200;
                    for (int k = 0; k <= n; k++)
                    {
                        double s = drawn.S0 + (drawn.S1 - (double)drawn.S0) * k / n;
                        SheetProjection.PointAt(c, s, out double x, out double y);
                        // Float residual of the shader's distance at this point, in nautical miles.
                        double resNm = drawn.Distance((float)x, (float)y) / metresPerNm;
                        m_Sheet.PaperToLatLon(x, y, out double lat, out double lon);
                        Vec3d p = SheetProjection.ToVector(lat, lon);
                        double offLine = Math.Abs(Math.Asin(Math.Max(-1, Math.Min(1, Vec3d.Dot(p, pole)))));
                        double beyond = Math.Max(0.0, AngleRad(e1, p) + AngleRad(p, e2) - span) * 0.5;
                        double errNm = (offLine + beyond) * Angles.RadToDeg * 60.0 + resNm;
                        worstNm = Math.Max(worstNm, errNm);
                        worstFloat = Math.Max(worstFloat, resNm);
                        if (k == 0 || k == n)
                        {
                            double endErr = Math.Min(AngleRad(p, e1), AngleRad(p, e2)) * Angles.RadToDeg * 60.0;
                            Assert.That(endErr, Is.LessThan(0.1), $"LOP {i} end at zoom {z}");
                        }
                    }
                    // Core's foot of the intercept lies on the drawn line.
                    m_Sheet.LatLonToPaper(lop.FootLatDeg, lop.FootLonDeg, out double fx, out double fy);
                    Assert.That(drawn.Distance((float)fx, (float)fy) / metresPerNm, Is.LessThan(0.1), $"foot of LOP {i} at zoom {z}");
                    Assert.That(drawn.InRange((float)fx, (float)fy), Is.True, $"foot within the drawn LOP {i} at zoom {z}");
                }
            }
            TestContext.WriteLine($"drawn LOP vs Core LOP: worst {worstNm:E2} nm (of which float shader residual {worstFloat:E2} nm)");
            Assert.That(worstNm, Is.LessThan(0.1));
        }

        [Test]
        public void DrawnCirclesAreAtTheRadiusFromTheGpAtEveryZoom()
        {
            double worstNm = 0;
            int samples = 0;
            double diag = PlottingSheet.MapHalf.magnitude;
            foreach (float z in Zooms)
            {
                m_Sheet.Zoom = z;
                double metresPerNm = m_Sheet.View.MetresPerNm;
                for (int i = 0; i < m_Demo.Sights.Count; i++)
                {
                    var s = m_Demo.Sights[i];
                    Vec3d gp = SheetProjection.ToVector(s.GpLatDeg, s.GpLonDeg);
                    SheetPlotCurve drawn = m_Sheet.GetSightPrimitives(i).Circle;
                    SheetCurve c = drawn.ToCurve();
                    double half = SheetProjection.VisibleHalfRange(c, diag);
                    if (half < 0) continue;   // not on the sheet at this zoom
                    const int n = 200;
                    for (int k = 0; k <= n; k++)
                    {
                        SheetProjection.PointAt(c, -half + 2 * half * k / n, out double x, out double y);
                        double resNm = drawn.Distance((float)x, (float)y) / metresPerNm;
                        m_Sheet.PaperToLatLon(x, y, out double lat, out double lon);
                        double distNm = AngleRad(gp, SheetProjection.ToVector(lat, lon)) * Angles.RadToDeg * 60.0;
                        worstNm = Math.Max(worstNm, Math.Abs(distNm - s.RadiusDeg * 60.0) + resNm);
                        samples++;
                    }
                }
            }
            TestContext.WriteLine($"{samples} samples; drawn circle radius error worst {worstNm:E2} nm");
            Assert.That(samples, Is.GreaterThan(1000));
            Assert.That(worstNm, Is.LessThan(0.01));
        }

        [Test]
        public void ConstructionFadesInAndCirclesCarryTheOceanView()
        {
            m_Sheet.Zoom = 0f;
            for (int i = 0; i < 3; i++)
            {
                var p = m_Sheet.GetSightPrimitives(i);
                Assert.That(p.Circle.Alpha, Is.GreaterThan(0.5f));
                Assert.That(p.Lop.Alpha, Is.EqualTo(0f), "LOP hidden at ocean scale");
            }
            m_Sheet.Zoom = 1f;
            for (int i = 0; i < 3; i++)
                Assert.That(m_Sheet.GetSightPrimitives(i).Lop.Alpha, Is.GreaterThan(0.9f), "LOP drawn at the fine end");
            var labels = m_Sheet.VisibleLabels();
            Assert.That(labels, Has.Some.Contains("°") .And.Some.EndsWith("N"));
            Assert.That(labels, Has.Some.EqualTo(DeskFormat.Latitude(m_Demo.Fix.LatDeg) + "\n" + DeskFormat.Longitude(m_Demo.Fix.LonDeg)));
        }
    }
}
