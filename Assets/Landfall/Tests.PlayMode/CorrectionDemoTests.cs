using System.Collections;
using Landfall.Common;
using Landfall.Core;
using Landfall.Play;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Landfall.PlayModeTests
{
    /// <summary>
    /// Wordless teaching. Holding a slip's R line with the controller tip takes the air away: World.RefractionScale
    /// eases to 0 and a low star's apparent altitude falls by exactly Core's refraction; lifting the tip gives the air
    /// back. Then beat 1: the ghost controller shows the pointing gesture after the idle delay, and does not once the
    /// player has pointed at a star.
    /// </summary>
    public sealed class CorrectionDemoTests : MainSceneFixture
    {
        static readonly Vector3 k_LeftParked = new Vector3(-0.5f, 1.0f, 0.1f);
        static readonly Vector3 k_RightParked = new Vector3(0.35f, 1.3f, 0.1f);

        [UnityTest]
        public IEnumerator NoAirDropsLowStarsAndGhostShowsPointing()
        {
            var w = World.Instance;
            var v = Voyage.Instance;
            SpawnSimulator();
            yield return WaitForSimulatedDevices();
            TakeOverSimulatedControllers();
            var right = SimulatedController(right: true);
            var rotation = Quaternion.identity;
            QueueControllerState(SimulatedController(right: false), k_LeftParked, rotation, false);
            QueueControllerState(right, k_RightParked, rotation, false);

            var slips = Object.FindFirstObjectByType<SightSlips>();
            try
            {
                DebugHooks.Set(DebugHooks.KeyUtc, "2026-11-23T21:30:00Z");
                DebugHooks.Set(Navigator.KeySights, "demo");
                w.TimeScale = 0.0;
                yield return WaitFrames(3);
                Assert.That(slips.Count, Is.EqualTo(3), "three slips from sights=demo");

                // A navigational star low in the east or west, visible now.
                var low = SkyTarget.None;
                for (int k = 0; k < NavStars.Count && low == SkyTarget.None; k++)
                {
                    var t = SkyTarget.NavStar(k);
                    if (t == SkyTarget.None || !w.IsVisible(t)) continue;
                    double a = w.AltAz(t).AltApparent;
                    if (a > 1.0 && a < 8.0) low = t;
                }
                Assert.That(low, Is.Not.EqualTo(SkyTarget.None), "a navigational star between 1 and 8 degrees up");
                double alt0 = w.AltAz(low).AltApparent;
                double rArcmin = Corrections.RefractionArcmin(alt0, w.TemperatureC, w.PressureHpa);

                var cameraOffset = Rig.Origin.CameraFloorOffsetObject.transform;
                Vector3 TrackingPoseForTip(Vector3 tipWorld) => cameraOffset.InverseTransformPoint(tipWorld - cameraOffset.rotation * rotation * slips.TipOffset);
                var line = slips.RowCentre(0, SlipRowKind.Refraction);

                // Tip on the R line: the air goes.
                QueueControllerState(right, TrackingPoseForTip(line + Vector3.up * 0.002f), rotation, false);
                yield return WaitUntil(() => v.Demos.Row == SlipRowKind.Refraction, "the R line is held");
                yield return WaitUntil(() => w.RefractionScale == 0.0, "no air", CorrectionDemos.AirSeconds + 5f);
                yield return WaitFrames(2);
                double alt1 = w.AltAz(low).AltApparent;
                TestContext.WriteLine($"{w.Name(low)}: {alt0:F4} deg with air, {alt1:F4} without; fell {(alt0 - alt1) * 60.0:F3}', Core R {rArcmin:F3}'");
                Assert.That((alt0 - alt1) * 60.0, Is.EqualTo(rArcmin).Within(0.01), "the star falls by Core's refraction");
                Assert.That(alt1, Is.EqualTo(w.AltAz(low).AltTrue).Within(1e-9), "at its true place");

                // Lift off: the air comes back.
                QueueControllerState(right, TrackingPoseForTip(line + Vector3.up * 0.05f), rotation, false);
                yield return WaitUntil(() => v.Demos.Row == null, "the R line is let go");
                yield return WaitUntil(() => w.RefractionScale == 1.0, "air restored", CorrectionDemos.AirSeconds + 5f);
                yield return WaitFrames(2);
                Assert.That(w.AltAz(low).AltApparent, Is.EqualTo(alt0).Within(1e-9), "back where it appeared");

                // Beat 1: the ghost points after the idle delay ...
                var ghost = v.Ghost;
                ghost.FirstDelaySeconds = 0.5f;
                DebugHooks.Set(Voyage.KeyBeat, "1");
                Assert.That(ghost.IsShowing, Is.False, "nothing at once");
                yield return WaitUntil(() => ghost.IsShowing, "a ghost cue after the idle delay", 5f);
                Assert.That(ghost.Current, Is.EqualTo(Gesture.PointAtStar));

                // ... and not once the player has pointed at a star.
                DebugHooks.Set(Voyage.KeyBeat, null);
                DebugHooks.Set(Voyage.KeyBeat, "1");
                Assert.That(ghost.IsShowing, Is.False, "a new beat clears the ghost");
                w.Highlight = SkyTarget.NavStar(1);
                float until = Time.time + 1.5f;
                while (Time.time < until) { yield return null; Assert.That(ghost.IsShowing, Is.False, "no ghost after pointing"); }
                Assert.That(ghost.ShowCount, Is.EqualTo(0));
                Assert.That(v.Beat, Is.EqualTo(1), "one star does not end the beat");
            }
            finally
            {
                w.TimeScale = 1.0;
                DebugHooks.Set(Voyage.KeyBeat, null);
                DebugHooks.Set(Navigator.KeySights, null);
                DebugHooks.Set(DebugHooks.KeyUtc, null);
                QueueControllerState(right, k_RightParked, rotation, false);
            }
        }
    }
}
