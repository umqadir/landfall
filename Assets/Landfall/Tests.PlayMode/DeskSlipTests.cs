using System.Collections;
using System.Collections.Generic;
using Landfall.Common;
using Landfall.Play;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Landfall.PlayModeTests
{
    /// <summary>
    /// Sight slips in the Main scene, touched with the simulated controllers: the demo builds three slips, the
    /// controller tip on slip 1's Dip line raises RowTouched and RowHeld down, leaving raises RowHeld up, and the tip
    /// on the header raises BodyTouched.
    /// </summary>
    public sealed class DeskSlipTests : MainSceneFixture
    {
        static readonly Vector3 k_LeftParked = new Vector3(-0.5f, 1.0f, 0.1f);
        static readonly Vector3 k_RightParked = new Vector3(0.35f, 1.3f, 0.1f);

        [UnityTest]
        public IEnumerator ControllerTip_TouchesHoldsAndReleasesRows()
        {
            SpawnSimulator();
            yield return WaitForSimulatedDevices();
            TakeOverSimulatedControllers();
            var right = SimulatedController(right: true);
            var left = SimulatedController(right: false);
            var rotation = Quaternion.identity;
            QueueControllerState(left, k_LeftParked, rotation, false);
            QueueControllerState(right, k_RightParked, rotation, false);

            var slips = Object.FindFirstObjectByType<SightSlips>();
            Assert.That(slips, Is.Not.Null, "SightSlips in the scene");
            DebugHooks.Set(SightSlips.KeyDemo, "3");
            yield return WaitFrames(3);
            Assert.That(slips.Count, Is.EqualTo(3), "three demo slips");
            for (int i = 0; i < 3; i++)
            {
                var c = slips.GetContent(i);
                Assert.That(c.Body, Is.Not.Empty, $"slip {i} body");
                Assert.That(c.Intercept, Is.Not.Empty, $"slip {i} intercept");
            }

            var touched = new List<(int, SlipRowKind)>();
            var held = new List<(int, SlipRowKind, bool)>();
            var bodies = new List<int>();
            slips.RowTouched += (i, k) => touched.Add((i, k));
            slips.RowHeld += (i, k, down) => held.Add((i, k, down));
            slips.BodyTouched += i => bodies.Add(i);

            var cameraOffset = Rig.Origin.CameraFloorOffsetObject.transform;
            Vector3 TrackingPoseForTip(Vector3 tipWorld)
            {
                var handRotation = cameraOffset.rotation * rotation;
                return cameraOffset.InverseTransformPoint(tipWorld - handRotation * slips.TipOffset);
            }

            // Hover 3 cm above the Dip line of slip 1: no touch yet.
            var dip = slips.RowCentre(1, SlipRowKind.Dip);
            QueueControllerState(right, TrackingPoseForTip(dip + Vector3.up * 0.03f), rotation, false);
            yield return WaitUntil(() => Vector3.Distance(Rig.RightHand.TransformPoint(slips.TipOffset), dip + Vector3.up * 0.03f) < 0.002f,
                "right controller tip above the Dip line");
            yield return WaitFrames(2);
            Assert.That(touched, Is.Empty, "hovering does not touch");

            // Down to 2 mm above the paper, a little off the line's centre: touched and held.
            var onDip = dip + Vector3.up * 0.002f + new Vector3(0.008f, 0f, -0.002f);
            QueueControllerState(right, TrackingPoseForTip(onDip), rotation, false);
            yield return WaitUntil(() => touched.Count > 0, "RowTouched after the tip reaches the Dip line");
            Assert.That(touched, Is.EqualTo(new List<(int, SlipRowKind)> { (1, SlipRowKind.Dip) }));
            Assert.That(held, Is.EqualTo(new List<(int, SlipRowKind, bool)> { (1, SlipRowKind.Dip, true) }));

            // Stay: still held, no repeats.
            yield return WaitFrames(5);
            Assert.That(touched.Count, Is.EqualTo(1), "one touch while resting on the line");
            Assert.That(held.Count, Is.EqualTo(1), "no release while resting on the line");

            // Lift away: let go.
            QueueControllerState(right, TrackingPoseForTip(dip + Vector3.up * 0.05f), rotation, false);
            yield return WaitUntil(() => held.Count > 1, "RowHeld up after lifting off");
            Assert.That(held[1], Is.EqualTo((1, SlipRowKind.Dip, false)));

            // Header body name of slip 1.
            var body = slips.BodyCentre(1);
            QueueControllerState(right, TrackingPoseForTip(body + Vector3.up * 0.002f), rotation, false);
            yield return WaitUntil(() => bodies.Count > 0, "BodyTouched after the tip reaches the body name");
            Assert.That(bodies, Is.EqualTo(new List<int> { 1 }));
            Assert.That(touched.Count, Is.EqualTo(1), "the header is not a line");

            QueueControllerState(right, k_RightParked, rotation, false);
            yield return WaitFrames(3);
            DebugHooks.Set(SightSlips.KeyDemo, null);
        }
    }
}
