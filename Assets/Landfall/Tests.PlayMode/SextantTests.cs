using System.Collections;
using System.Linq;
using Landfall.Common;
using Landfall.Play;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.XR.Interaction.Toolkit.Inputs;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace Landfall.PlayModeTests
{
    /// <summary>
    /// The sextant with simulated controllers: the right hand picks it up from its tray, brings it to the eye (it
    /// seats), turns the micrometer with the thumbstick (detent haptics), pulls the trigger and receives SightMarked
    /// carrying exactly the reading the arm was set to.
    /// </summary>
    public sealed class SextantTests : MainSceneFixture
    {
        static readonly Vector3 k_LeftParked = new Vector3(-0.5f, 1.0f, 0.1f);

        [UnityTest]
        public IEnumerator Sextant_PickUpSeatTurnMicrometerAndMark()
        {
            SpawnSimulator();
            yield return WaitForSimulatedDevices();
            TakeOverSimulatedControllers();
            var right = SimulatedController(right: true);
            var left = SimulatedController(right: false);
            var sextant = InstrumentsRoot.Instance.Sextant as SextantDevice;
            Assert.That(sextant, Is.Not.Null, "InstrumentsRoot.Sextant is a SextantDevice");
            var hand = InstrumentsRoot.Instance.Right;
            var space = Rig.Origin.CameraFloorOffsetObject.transform;
            var modality = Rig.Origin.GetComponent<XRInputModalityManager>();

            // Right controller somewhere in front, then exactly over the sextant's grab volume.
            var rotation = Quaternion.identity;
            var position = new Vector3(0.2f, 1.0f, 0.3f);
            QueueController(left, k_LeftParked, rotation);
            QueueController(right, position, rotation);
            yield return WaitUntil(() => modality.rightController.activeInHierarchy
                                         && Vector3.Distance(modality.rightController.transform.position, space.TransformPoint(position)) < 0.01f,
                "right controller active at its start pose");
            var interactor = modality.rightController.GetComponentsInChildren<NearFarInteractor>().Single();
            var castOffset = interactor.nearInteractionCaster.effectiveCastOrigin.position - modality.rightController.transform.position;
            var grabPoint = sextant.Body.colliders[0].bounds.center;
            position = space.InverseTransformPoint(grabPoint - castOffset);
            QueueController(right, position, rotation);
            yield return WaitFrames(3);
            Assert.That(sextant.Held, Is.False, "not held before the grip");

            // Pick up.
            QueueController(right, position, rotation, grip: 1f);
            yield return WaitUntil(() => sextant.Held && sextant.Body.Holder == hand, "sextant held by the right hand");
            Assert.That(sextant.AtEye, Is.False, "held low after the pick-up");

            // Turn the wrist so the telescope points where the head looks, then bring the eyepiece to the eye.
            var turned = Quaternion.FromToRotation(sextant.Body.transform.forward, Rig.Head.forward) * rotation;
            QueueController(right, position, turned, grip: 1f);
            yield return WaitFrames(5);
            var eyepiece = Holdable.Compose(hand.Pose, sextant.Body.HandOffset).position;
            var eye = Rig.Head.position + Rig.Head.forward * 0.03f;
            position += space.InverseTransformVector(eye - eyepiece);
            int pulsesBeforeSeat = hand.HapticPulseCount;
            QueueController(right, position, turned, grip: 1f);
            yield return WaitUntil(() => sextant.AtEye, "sextant seated at the eye");
            Assert.That(hand.HapticPulseCount, Is.GreaterThan(pulsesBeforeSeat), "seating gives a haptic pulse");

            // Micrometer: thumbstick X to the right raises the reading, one detent per arcminute.
            double before = sextant.ReadingDeg;
            int pulsesBeforeTurn = hand.HapticPulseCount;
            QueueController(right, new SimulatedControllerInput
            {
                Position = position, Rotation = turned, Grip = 1f, Thumbstick = new Vector2(0.8f, 0f),
            });
            yield return WaitUntil(() => sextant.ReadingDeg >= before + 3.0 / 60.0, "micrometer turned through 3 arcminutes");
            QueueController(right, position, turned, grip: 1f);
            yield return WaitFrames(5);
            double set = sextant.ReadingDeg;
            Assert.That(set, Is.GreaterThan(before), "reading after turning the micrometer");
            Assert.That(hand.HapticPulseCount - pulsesBeforeTurn, Is.GreaterThanOrEqualTo(3), "a detent per arcminute");

            // Mark.
            SightMark? mark = null;
            sextant.SightMarked += m => mark = m;
            QueueController(right, position, turned, grip: 1f, trigger: 1f);
            yield return WaitUntil(() => mark.HasValue, "SightMarked after pulling the trigger");
            var world = World.Instance;
            Assert.That(mark.Value.HsDeg, Is.EqualTo(set), "Hs is the reading exactly as set");
            Assert.That(sextant.ReadingDeg, Is.EqualTo(set), "marking does not move the arm");
            Assert.That(sextant.AtEye, Is.True, "still at the eye");
            Assert.That(mark.Value.Target, Is.EqualTo(SkyTarget.None), "no target while World.Pick finds none");
            Assert.That(mark.Value.HeightOfEyeM, Is.EqualTo(world.HeightOfEyeM).Within(0.05), "height of eye");
            Assert.That(System.Math.Abs((mark.Value.ChronometerTime - world.ChronometerTime).TotalSeconds), Is.LessThan(1.0), "chronometer time");

            // Let go: it unseats and starts home.
            QueueController(right, position, turned);
            yield return WaitUntil(() => !sextant.Held && !sextant.AtEye, "released and unseated");
        }
    }
}
