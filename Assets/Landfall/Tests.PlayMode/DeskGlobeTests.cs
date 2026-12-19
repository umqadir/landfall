using System.Collections;
using System.Collections.Generic;
using Landfall.App;
using Landfall.Core;
using Landfall.Play;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Simulation;

namespace Landfall.PlayModeTests
{
    /// <summary>The globe driven by simulated controllers: rolling by hand, the pin staying on top, the two-handed zoom
    /// and touching a GP dot.</summary>
    public sealed class DeskGlobeTests : MainSceneFixture
    {
        const float Tolerance = 0.002f;

        Globe m_Globe;
        Transform m_Offset;
        XRSimulatedController m_Left, m_Right;

        IEnumerator Setup()
        {
            m_Globe = Bootstrap.Instance.Play.Desk.Globe;
            Assert.That(m_Globe, Is.Not.Null, "DeskRoot built a globe");
            m_Globe.ApplyOwnDrag = true;
            m_Globe.SetPosition(40, -40);
            m_Globe.Zoom = 1f;
            SpawnSimulator();
            yield return WaitForSimulatedDevices();
            TakeOverSimulatedControllers();
            m_Left = SimulatedController(right: false);
            m_Right = SimulatedController(right: true);
            m_Offset = Rig.Origin.CameraFloorOffsetObject.transform;
            yield return Pose(false, m_Globe.Centre + new Vector3(-0.5f, 0.1f, -0.4f), Quaternion.identity, false);
            yield return Pose(true, m_Globe.Centre + new Vector3(0.5f, 0.1f, -0.4f), Quaternion.identity, false);
        }

        // Puts a controller at a world pose (through the XR Origin's tracking space) and waits until the hand follows.
        IEnumerator Pose(bool right, Vector3 world, Quaternion rotation, bool grip)
        {
            var local = m_Offset.InverseTransformPoint(world);
            var localRot = Quaternion.Inverse(m_Offset.rotation) * rotation;
            QueueControllerState(right ? m_Right : m_Left, local, localRot, grip);
            var hand = right ? Rig.RightHand : Rig.LeftHand;
            yield return WaitUntil(() => Vector3.Distance(hand.position, world) < 1e-3f, $"{(right ? "right" : "left")} hand at {world:F3}");
            yield return null;
        }

        void AssertPinOnTop(string when)
        {
            Assert.That(m_Globe.TryGetSurfacePosition(m_Globe.LatitudeDeg, m_Globe.LongitudeDeg, out var top), Is.True, when);
            var expected = m_Globe.Centre + Vector3.up * Globe.Radius;
            Assert.That(Vector3.Distance(top, expected), Is.LessThan(Tolerance),
                $"{when}: the position on top ({m_Globe.LatitudeDeg:F3}, {m_Globe.LongitudeDeg:F3}) is drawn at {top:F4}, not under the pin at {expected:F4}");
            var pin = m_Globe.TrueFrame.Find("Boat Pin");
            Assert.That(pin, Is.Not.Null, "pin");
            Assert.That(Vector3.Angle(pin.up, Vector3.up), Is.LessThan(0.01f), $"{when}: pin vertical");
        }

        [UnityTest]
        public IEnumerator RollingWithOneHandMovesThePositionAndKeepsThePinOnTop()
        {
            yield return Setup();
            var dragged = new List<Vector2>();
            m_Globe.PositionDragged += (lat, lon) => dragged.Add(new Vector2((float)lat, (float)lon));
            var c = m_Globe.Centre;
            float r = Globe.Radius + 0.01f;
            Vector3 OnGlass(float northDeg, float eastDeg) =>
                c + Quaternion.Euler(northDeg, 0, -eastDeg) * Vector3.up * r;   // tilt the top toward +Z (north) and +X (east)

            yield return Pose(true, OnGlass(-10, 0), Quaternion.identity, false);
            yield return Pose(true, OnGlass(-10, 0), Quaternion.identity, true);
            Assert.That(m_Globe.IsRolling, Is.True, "grip at the glass starts a roll");
            AssertPinOnTop("at grab");

            // Pull the grabbed glass north (away from the player): the earth turns under the pin so the new top is the
            // point that was south of it.
            for (int i = 1; i <= 10; i++)
            {
                yield return Pose(true, OnGlass(-10 + 2f * i, 0), Quaternion.identity, true);
                AssertPinOnTop($"north drag step {i}");
            }
            Assert.That(dragged.Count, Is.GreaterThan(0), "PositionDragged raised");
            Assert.That(m_Globe.LatitudeDeg, Is.EqualTo(20.0).Within(0.6), "20 deg pulled north = 20 deg further south on top");
            Assert.That(m_Globe.LongitudeDeg, Is.EqualTo(-40.0).Within(0.6), "longitude unchanged by a north-south pull");

            // Pull it east: the new top lies west.
            for (int i = 1; i <= 5; i++)
            {
                yield return Pose(true, OnGlass(10, 3f * i), Quaternion.identity, true);
                AssertPinOnTop($"east drag step {i}");
            }
            Assert.That(m_Globe.LongitudeDeg, Is.LessThan(-50.0), "pulling east brings western longitudes on top");
            var last = dragged[dragged.Count - 1];
            Assert.That(last.x, Is.EqualTo((float)m_Globe.LatitudeDeg).Within(1e-3f), "last event matches the applied latitude");

            yield return Pose(true, OnGlass(10, 15), Quaternion.identity, false);
            Assert.That(m_Globe.IsRolling, Is.False, "released");
            double latAtRelease = m_Globe.LatitudeDeg;
            yield return Pose(true, OnGlass(-20, 0), Quaternion.identity, false);
            Assert.That(m_Globe.LatitudeDeg, Is.EqualTo(latAtRelease), "no roll after release");
        }

        [UnityTest]
        public IEnumerator PullingBothHandsApartZoomsIn()
        {
            yield return Setup();
            var c = m_Globe.Centre;
            var leftAt = c + new Vector3(-Globe.Radius - 0.015f, 0.06f, 0f);
            var rightAt = c + new Vector3(Globe.Radius + 0.015f, 0.06f, 0f);
            yield return Pose(false, leftAt, Quaternion.identity, false);
            yield return Pose(true, rightAt, Quaternion.identity, false);
            QueueControllerState(m_Left, m_Offset.InverseTransformPoint(leftAt), Quaternion.identity, true);
            QueueControllerState(m_Right, m_Offset.InverseTransformPoint(rightAt), Quaternion.identity, true);
            yield return WaitUntil(() => m_Globe.IsZooming, "both grips at the glass start a zoom");
            double lat = m_Globe.LatitudeDeg, lon = m_Globe.LongitudeDeg;
            for (int i = 1; i <= 8; i++)
            {
                var spread = new Vector3(0.015f * i, 0, 0);
                yield return Pose(false, leftAt - spread, Quaternion.identity, true);
                yield return Pose(true, rightAt + spread, Quaternion.identity, true);
            }
            Assert.That(m_Globe.Zoom, Is.GreaterThan(2.5f), "hands moved apart magnify the map");
            Assert.That(m_Globe.LatitudeDeg, Is.EqualTo(lat), "zooming does not move the position");
            Assert.That(m_Globe.LongitudeDeg, Is.EqualTo(lon));
            AssertPinOnTop("zoomed");

            var end = new Vector3(0.12f, 0, 0);
            QueueControllerState(m_Left, m_Offset.InverseTransformPoint(leftAt - end), Quaternion.identity, false);
            QueueControllerState(m_Right, m_Offset.InverseTransformPoint(rightAt + end), Quaternion.identity, false);
            yield return WaitUntil(() => !m_Globe.IsZooming && !m_Globe.IsRolling, "both grips released");
            Assert.That(m_Globe.LatitudeDeg, Is.EqualTo(lat), "releasing does not move the position");
            float zoomed = m_Globe.Zoom;
            m_Globe.ZoomHome();
            yield return WaitUntil(() => m_Globe.Zoom == 1f, "ZoomHome eases back to the true globe");
            Assert.That(zoomed, Is.GreaterThan(2.5f));
        }

        [UnityTest]
        public IEnumerator TouchingADotRaisesDotTouchedWithItsKey()
        {
            yield return Setup();
            Bootstrap.Instance.Play.Desk.enabled = false;   // keep these test dots instead of World's live GPs
            m_Globe.SetDots(new[]
            {
                new GlobeDot(7, "Test A", 47.0, -36.0, 1.0f, GlobeDotKind.Star),
                new GlobeDot(9, "Test B", 30.0, -52.0, 1.0f, GlobeDotKind.Star),
            });
            var touched = new List<int>();
            var hovered = new List<int>();
            m_Globe.DotTouched += k => touched.Add(k);
            m_Globe.DotHovered += k => hovered.Add(k);
            Assert.That(m_Globe.TryGetDotPosition(7, out var dot), Is.True, "dot 7 is on the glass");
            var inward = (m_Globe.Centre - dot).normalized;
            var rot = Quaternion.LookRotation(inward, Vector3.up);

            // Tip 1.5 cm off the dot: hover, no touch.
            yield return Pose(true, dot - inward * (0.015f + m_Globe.TipOffset), rot, false);
            yield return null;
            Assert.That(m_Globe.HoveredKey, Is.EqualTo(7), "hovering");
            Assert.That(hovered, Does.Contain(7), "DotHovered(7)");
            Assert.That(touched, Is.Empty, "not touched yet");

            // Tip on the dot.
            yield return Pose(true, dot - inward * (0.002f + m_Globe.TipOffset), rot, false);
            yield return null;
            Assert.That(touched, Is.EqualTo(new[] { 7 }), "DotTouched(7) once");
            Assert.That(m_Globe.Highlight, Is.EqualTo(7), "touch highlights in phase A");

            // Away: hover clears.
            yield return Pose(true, dot - inward * 0.2f, rot, false);
            yield return WaitFrames(2);
            Assert.That(m_Globe.HoveredKey, Is.EqualTo(-1), "hover cleared");
            Assert.That(hovered[hovered.Count - 1], Is.EqualTo(-1), "DotHovered(-1)");
        }

        [UnityTest]
        public IEnumerator GpOfAStarIsParallelToItsSkyDirection()
        {
            yield return null;
            m_Globe = Bootstrap.Instance.Play.Desk.Globe;
            m_Globe.Zoom = 1f;
            var world = Landfall.Common.World.Instance;
            world.TimeScale = 0;
            world.SetTime(Globe.DemoUtc);
            world.SetPosition(40, -40);
            yield return null;   // the desk moves World's live GP dots
            double ut = UtTime.FromDateTime(Globe.DemoUtc);
            int vega = NavStars.IndexOf("Vega");
            Almanac.Star(vega, ut, out double sha, out double dec);
            double gha = Angles.Norm360(Almanac.GhaAries(ut) + sha);
            Assert.That(m_Globe.TryGetDotPosition(vega, out var p), Is.True);
            SightReduction.HcZn(40, dec, SightReduction.Lha(gha, -40), out double hc, out double zn);
            var sky = new Vector3((float)(Angles.Sind(zn) * Angles.Cosd(hc)), (float)Angles.Sind(hc), (float)(Angles.Cosd(zn) * Angles.Cosd(hc)));
            Assert.That(Vector3.Angle((p - m_Globe.Centre).normalized, sky), Is.LessThan(0.01f), "centre-to-GP direction equals the sky direction");
        }
    }
}
