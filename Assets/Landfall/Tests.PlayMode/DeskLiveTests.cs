using System;
using System.Collections;
using Landfall.App;
using Landfall.Common;
using Landfall.Core;
using Landfall.Play;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Landfall.PlayModeTests
{
    /// <summary>The desk live from World: the navigator's fix from demo marks, rolling the globe moves World, and the
    /// sheet draws the navigator's lines of position where Core puts them.</summary>
    public sealed class DeskLiveTests : MainSceneFixture
    {
        static readonly DateTime Utc = new DateTime(2026, 11, 23, 21, 30, 0, DateTimeKind.Utc);
        const double Lat = 36.25, Lon = -24.75;

        static DeskRoot Desk => Bootstrap.Instance.Play.Desk;

        static double AngleRad(Vec3d a, Vec3d b) => Math.Atan2(Vec3d.Cross(a, b).Length, Vec3d.Dot(a, b));

        static double DistanceNm(double lat1, double lon1, double lat2, double lon2) =>
            AngleRad(EqualAltitudeCircle.ToVector(lat1, lon1), EqualAltitudeCircle.ToVector(lat2, lon2)) * Angles.RadToDeg * 60.0;

        static void PoseWorld()
        {
            var w = World.Instance;
            w.TimeScale = 0;
            w.SetTime(Utc);
            w.SetPosition(Lat, Lon);
        }

        [UnityTest]
        public IEnumerator ThreeDemoMarksFixWithinATenthOfAMile()
        {
            PoseWorld();
            var nav = Desk.Navigator;
            nav.AddDemoSights();
            yield return null;
            var w = World.Instance;
            Assert.That(nav.Sights.Count, Is.EqualTo(3));
            Assert.That(nav.HasFix, Is.True, "fix from three sights");
            double nm = DistanceNm(nav.Fix.LatDeg, nav.Fix.LonDeg, w.LatitudeDeg, w.LongitudeDeg);
            double drNm = DistanceNm(w.DrLatitudeDeg, w.DrLongitudeDeg, w.LatitudeDeg, w.LongitudeDeg);
            TestContext.WriteLine($"stars {nav.Sights[0].Name}, {nav.Sights[1].Name}, {nav.Sights[2].Name}; DR {drNm:F2} nm off; fix {nm:E2} nm from truth");
            Assert.That(drNm, Is.GreaterThan(3.0), "the DR is off the truth, so the fix had to move");
            Assert.That(nm, Is.LessThan(0.1));
            Assert.That(Desk.Sheet.SightCount, Is.EqualTo(3), "sheet shows the sights");
            Assert.That(Desk.Slips.Count, Is.EqualTo(3), "one slip per sight");
            Assert.That(Desk.Slips.GetContent(2).Intercept, Is.Not.Null, "slip worked to the intercept");
        }

        [UnityTest]
        public IEnumerator RollingTheGlobeMovesWorldAndKeepsThePinOnTop()
        {
            PoseWorld();
            var globe = Desk.Globe;
            Assert.That(globe.ApplyOwnDrag, Is.False, "the desk routes drags through World");
            SpawnSimulator();
            yield return WaitForSimulatedDevices();
            TakeOverSimulatedControllers();
            var offset = Rig.Origin.CameraFloorOffsetObject.transform;
            var right = SimulatedController(right: true);
            QueueControllerState(SimulatedController(right: false), offset.InverseTransformPoint(globe.Centre + new Vector3(-0.5f, 0.1f, -0.4f)), Quaternion.identity, false);

            IEnumerator Pose(Vector3 world, bool grip)
            {
                QueueControllerState(right, offset.InverseTransformPoint(world), Quaternion.Inverse(offset.rotation), grip);
                yield return WaitUntil(() => Vector3.Distance(Rig.RightHand.position, world) < 1e-3f, $"right hand at {world:F3}");
                yield return null;
            }
            Vector3 OnGlass(float northDeg) => globe.Centre + Quaternion.Euler(northDeg, 0, 0) * Vector3.up * (Globe.Radius + 0.01f);

            yield return Pose(OnGlass(-10), false);
            yield return Pose(OnGlass(-10), true);
            Assert.That(globe.IsRolling, Is.True, "grip at the glass starts a roll");
            for (int i = 1; i <= 10; i++) yield return Pose(OnGlass(-10 + 2f * i), true);
            yield return Pose(OnGlass(10), false);

            var w = World.Instance;
            TestContext.WriteLine($"World after a 20° pull north: {w.LatitudeDeg:F3}, {w.LongitudeDeg:F3}");
            Assert.That(w.LatitudeDeg, Is.EqualTo(Lat - 20.0).Within(0.6), "pulling the glass north brings the south on top");
            Assert.That(w.LongitudeDeg, Is.EqualTo(Lon).Within(0.6));
            Assert.That(globe.LatitudeDeg, Is.EqualTo(w.LatitudeDeg).Within(1e-9), "globe shows World's position");
            Assert.That(globe.LongitudeDeg, Is.EqualTo(w.LongitudeDeg).Within(1e-9));
            Assert.That(globe.TryGetSurfacePosition(w.LatitudeDeg, w.LongitudeDeg, out var top), Is.True);
            Assert.That(Vector3.Distance(top, globe.Centre + Vector3.up * Globe.Radius), Is.LessThan(0.002f), "World's position is on top, under the pin");
            var pin = globe.TrueFrame.Find("Boat Pin");
            Assert.That(pin, Is.Not.Null, "pin");
            Assert.That(Vector3.Angle(pin.up, Vector3.up), Is.LessThan(0.01f), "pin vertical");
        }

        [UnityTest]
        public IEnumerator PlottedLinesOfPositionLieOnCoresAtEveryZoom()
        {
            PoseWorld();
            var nav = Desk.Navigator;
            nav.AddDemoSights();
            yield return null;
            var sheet = Desk.Sheet;
            double worstNm = 0;
            foreach (float z in new[] { 0f, 0.25f, 0.5f, 0.75f, 1f })
            {
                sheet.Zoom = z;
                double metresPerNm = sheet.View.MetresPerNm;
                for (int i = 0; i < nav.Sights.Count; i++)
                {
                    Lop lop = nav.Sights[i].Lop;
                    lop.EndPoints(DeskRoot.LopHalfLengthNm, out double a1, out double o1, out double a2, out double o2);
                    Vec3d e1 = EqualAltitudeCircle.ToVector(a1, o1), e2 = EqualAltitudeCircle.ToVector(a2, o2);
                    Vec3d pole = Vec3d.Cross(e1, e2).Normalized;
                    double span = AngleRad(e1, e2);
                    SheetPlotCurve drawn = sheet.GetSightPrimitives(i).Lop;
                    SheetCurve c = drawn.ToCurve();
                    const int n = 100;
                    for (int k = 0; k <= n; k++)
                    {
                        SheetProjection.PointAt(c, drawn.S0 + (drawn.S1 - (double)drawn.S0) * k / n, out double x, out double y);
                        double resNm = drawn.Distance((float)x, (float)y) / metresPerNm;   // the shader's own float residual
                        sheet.PaperToLatLon(x, y, out double lat, out double lon);
                        Vec3d p = EqualAltitudeCircle.ToVector(lat, lon);
                        double offLine = Math.Abs(Math.Asin(Math.Max(-1, Math.Min(1, Vec3d.Dot(p, pole)))));
                        double beyond = Math.Max(0.0, AngleRad(e1, p) + AngleRad(p, e2) - span) * 0.5;
                        worstNm = Math.Max(worstNm, (offLine + beyond) * Angles.RadToDeg * 60.0 + resNm);
                    }
                }
            }
            TestContext.WriteLine($"sheet LOPs vs Core's: worst {worstNm:E2} nm over five zooms");
            Assert.That(worstNm, Is.LessThan(0.1));
        }
    }
}
