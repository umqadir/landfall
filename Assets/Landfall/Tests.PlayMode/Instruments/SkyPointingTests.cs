using System;
using System.Collections;
using Landfall.Common;
using Landfall.Core;
using Landfall.Play;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Landfall.PlayModeTests
{
    /// <summary>Pointing names a star and a grip-drag about the pole turns time by the angle's sidereal equivalent.</summary>
    public sealed class SkyPointingTests : MainSceneFixture
    {
        static readonly Vector3 k_RightAt = new Vector3(0.25f, 1.3f, 0.1f);    // tracking space, clear of the table
        static readonly Vector3 k_LeftParked = new Vector3(-0.5f, 1.0f, 0.1f);
        const float DragDeg = 20f;
        const int DragSteps = 20;
        const double ToleranceSeconds = 5.0;   // 0.02 degrees of sky

        [UnityTest]
        public IEnumerator PointNamesStar_GripDragWestScrubsSiderealTime()
        {
            SpawnSimulator();
            yield return WaitForSimulatedDevices();
            TakeOverSimulatedControllers();
            var right = SimulatedController(right: true);
            var left = SimulatedController(right: false);

            var world = World.Instance;
            world.TimeScale = 0.0;
            world.SetPosition(40.0, -40.0);
            world.SetTime(new DateTime(2026, 11, 23, 23, 0, 0, DateTimeKind.Utc));
            var deneb = SkyTarget.NavStar(Array.IndexOf(NavStars.Names, "Deneb"));
            Assert.That(world.IsVisible(deneb), Is.True, "Deneb is up at 23:00 UT from 40N 40W");
            var pointing = UnityEngine.Object.FindAnyObjectByType<SkyPointing>();
            Assert.That(pointing, Is.Not.Null, "SkyPointing installed");
            var space = Rig.Origin.CameraFloorOffsetObject.transform;
            Quaternion Aim(Vector3 worldDir) => Quaternion.Inverse(space.rotation) * Quaternion.LookRotation(worldDir, Vector3.up);

            // Point the right controller at Deneb.
            var dir = world.Direction(deneb);
            QueueControllerState(left, k_LeftParked, Quaternion.Euler(60f, 0f, 0f), gripPressed: false);   // resting, aimed at the deck
            QueueControllerState(right, k_RightAt, Aim(dir), gripPressed: false);
            yield return WaitUntil(() => world.Highlight == deneb, "World.Highlight becomes Deneb");
            Assert.That(pointing.HandTarget(HandSide.Right), Is.EqualTo(deneb), "right hand's pick");

            // Grip and drag the ray westward about the celestial pole.
            QueueControllerState(right, k_RightAt, Aim(dir), gripPressed: true);
            yield return WaitUntil(() => pointing.Grab.DraggingHand == InstrumentsRoot.Instance.Right, "right hand drags the sky");
            var utc0 = world.Utc;
            float lat = (float)(world.LatitudeDeg * Mathf.Deg2Rad);
            var pole = new Vector3(0f, Mathf.Sin(lat), Mathf.Cos(lat));
            var d = dir;
            for (int i = 1; i <= DragSteps; i++)
            {
                // Rodrigues about the pole; positive angles carry stars from east to west.
                float a = DragDeg * i / DragSteps * Mathf.Deg2Rad;
                d = dir * Mathf.Cos(a) + Vector3.Cross(pole, dir) * Mathf.Sin(a) + pole * (Vector3.Dot(pole, dir) * (1f - Mathf.Cos(a)));
                QueueControllerState(right, k_RightAt, Aim(d), gripPressed: true);
                yield return null;
                yield return null;
            }
            yield return new WaitForSeconds(0.5f);   // hold still so the release does not coast
            QueueControllerState(right, k_RightAt, Aim(dir), gripPressed: false);
            yield return WaitUntil(() => pointing.Grab.DraggingHand == null, "grab released");
            yield return WaitFrames(5);
            Assert.That(pointing.Grab.IsCoasting, Is.False, "no coast after a still release");

            double expected = DragDeg / SkyGrab.SiderealDegPerSecond;   // about 4787 s
            double actual = (world.Utc - utc0).TotalSeconds;
            Assert.That(actual, Is.EqualTo(expected).Within(ToleranceSeconds), $"UTC advance for a {DragDeg} degree westward drag");
            Assert.That(Vector3.Angle(world.Direction(deneb), d), Is.LessThan(0.1f), "Deneb stayed under the hand");
        }
    }
}
