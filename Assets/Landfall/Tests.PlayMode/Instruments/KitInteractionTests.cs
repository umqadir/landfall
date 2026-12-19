using System.Collections;
using System.Linq;
using Landfall.Play;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Simulation;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace Landfall.PlayModeTests
{
    /// <summary>
    /// The Kit's hand input, holdables and grip controls driven by XRI's simulated controllers: HandInput reads every
    /// control, a Holdable is grabbed near, follows the hand rigidly, hides the controller model and eases home, a far
    /// ray cannot take it, a GripControl reports the signed twist, and haptic pulses are recorded.
    /// </summary>
    public sealed class KitInteractionTests : MainSceneFixture
    {
        static readonly Vector3 k_RightStart = new Vector3(0.2f, 1.0f, 0.35f);
        static readonly Vector3 k_LeftParked = new Vector3(-0.5f, 1.0f, 0.1f);
        const float Millimetre = 0.001f;

        XRSimulatedController m_Right, m_Left;

        static InstrumentsRoot Root => InstrumentsRoot.Instance;

        IEnumerator SetUpControllers()
        {
            SpawnSimulator();
            yield return WaitForSimulatedDevices();
            TakeOverSimulatedControllers();
            m_Right = SimulatedController(right: true);
            m_Left = SimulatedController(right: false);
            QueueController(m_Left, k_LeftParked, Quaternion.identity);
            QueueController(m_Right, k_RightStart, Quaternion.identity);
            var target = Rig.Origin.CameraFloorOffsetObject.transform.TransformPoint(k_RightStart);
            yield return WaitUntil(() => Root.Right.Modality == HandModality.Controller && Vector3.Distance(Root.Right.Pose.position, target) < Millimetre,
                "right hand tracked at its start pose");
            yield return WaitUntil(() => Rig.RightController.activeInHierarchy
                                         && Vector3.Distance(RightInteractor().nearInteractionCaster.effectiveCastOrigin.position, target) < 0.1f,
                "right controller (and its interactors) active at the hand");
            yield return WaitFrames(2);
        }

        NearFarInteractor RightInteractor() =>
            Rig.RightController.GetComponentsInChildren<NearFarInteractor>(true).Single();

        static T CreateInteractable<T>(string name, Vector3 position, Vector3 size) where T : Component
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.SetActive(false);
            go.name = name;
            go.transform.SetPositionAndRotation(position, Quaternion.identity);
            go.transform.localScale = size;
            var c = go.AddComponent<T>();
            ((XRBaseInteractable)(Component)c).interactionManager = Rig.InteractionManager;
            go.SetActive(true);
            return c;
        }

        [UnityTest]
        public IEnumerator HandInput_ReadsSimulatedControllerState()
        {
            yield return SetUpControllers();
            var right = Root.Right;
            Assert.That(right.Grip, Is.EqualTo(0f));
            Assert.That(right.GripPressed, Is.False);

            QueueController(m_Right, new SimulatedControllerInput
            {
                Position = k_RightStart, Rotation = Quaternion.identity, Grip = 0.8f, Trigger = 0.6f,
                Thumbstick = new Vector2(0.5f, -0.25f), PrimaryButton = true, SecondaryButton = false, ThumbstickClick = true,
            });
            yield return WaitUntil(() => right.GripPressed, "grip pressed");
            Assert.That(right.Modality, Is.EqualTo(HandModality.Controller));
            Assert.That(right.Grip, Is.EqualTo(0.8f).Within(1e-4f), "grip value");
            Assert.That(right.Trigger, Is.EqualTo(0.6f).Within(1e-4f), "trigger value");
            Assert.That(right.TriggerPressed, Is.True, "trigger button");
            Assert.That(right.Thumbstick.x, Is.EqualTo(0.5f).Within(1e-4f), "thumbstick x");
            Assert.That(right.Thumbstick.y, Is.EqualTo(-0.25f).Within(1e-4f), "thumbstick y");
            Assert.That(right.PrimaryButton, Is.True, "primary (A)");
            Assert.That(right.SecondaryButton, Is.False, "secondary (B)");
            Assert.That(right.ThumbstickClick, Is.True, "thumbstick click");
            Assert.That(right.IsPointing, Is.False, "no pointing with controllers");
            Assert.That(Root.Left.Grip, Is.EqualTo(0f), "left hand untouched");

            QueueController(m_Right, new SimulatedControllerInput { Position = k_RightStart, Rotation = Quaternion.identity, SecondaryButton = true });
            yield return WaitUntil(() => !right.GripPressed, "grip released");
            Assert.That(right.SecondaryButton, Is.True, "secondary (B)");
            Assert.That(right.PrimaryButton || right.TriggerPressed || right.ThumbstickClick, Is.False, "the rest released");
            Assert.That(right.Thumbstick, Is.EqualTo(Vector2.zero));

            var aim = right.AimRay;
            Assert.That(Vector3.Angle(aim.direction, right.Anchor.forward), Is.LessThan(0.5f), "simulator has no pointer pose: aim along the hand");
        }

        [UnityTest]
        public IEnumerator HandInput_PulseIsRecorded()
        {
            yield return SetUpControllers();
            var right = Root.Right;
            int before = right.HapticPulseCount;
            HapticPulse seen = default;
            int events = 0;
            right.Pulsed += (h, p) => { seen = p; events++; };
            right.Pulse(0.5f, 0.1f);
            right.Detent();
            Assert.That(right.HapticPulseCount, Is.EqualTo(before + 2));
            Assert.That(events, Is.EqualTo(2));
            Assert.That(seen.DurationSeconds, Is.EqualTo(0.012f).Within(1e-6f), "detent tick is short");
            Assert.That(right.LastPulse.Amplitude, Is.GreaterThan(0f));
            Assert.That(Root.Left.HapticPulseCount, Is.EqualTo(0), "left hand untouched");
        }

        [UnityTest]
        public IEnumerator Holdable_GrabbedNear_FollowsHand_HidesModel_ReturnsHome()
        {
            yield return SetUpControllers();
            var interactor = RightInteractor();
            var holdable = CreateInteractable<Holdable>("Test Holdable", interactor.nearInteractionCaster.effectiveCastOrigin.position + new Vector3(0f, 0f, 0.03f),
                new Vector3(0.05f, 0.03f, 0.08f));
            var home = holdable.HomeWorldPose;
            int grabbed = 0, released = 0, sounds = Root.Audio.PlayCount, pulses = Root.Right.HapticPulseCount;
            holdable.Grabbed += h => grabbed++;
            holdable.Released += h => released++;
            yield return WaitFrames(3);
            Assert.That(Rig.RightControllerModel.activeSelf, Is.True, "controller model visible before the grab");

            QueueController(m_Right, k_RightStart, Quaternion.identity, grip: 1f);
            yield return WaitUntil(() => holdable.IsHeld, "holdable grabbed by the right grip");
            Assert.That(holdable.Holder, Is.SameAs(Root.Right));
            Assert.That(grabbed, Is.EqualTo(1));
            Assert.That(Rig.RightControllerModel.activeSelf, Is.False, "controller model hidden while held");
            Assert.That(Root.Audio.PlayCount, Is.GreaterThan(sounds), "grab sound");
            Assert.That(Root.Right.HapticPulseCount, Is.GreaterThan(pulses), "grab haptic");
            var offset = Holdable.Relative(Root.Right.Pose, new Pose(holdable.transform.position, holdable.transform.rotation));

            // Move and turn the hand: the object keeps its grab offset exactly (within 1 mm and 0.1 degree).
            var moved = k_RightStart + new Vector3(-0.15f, 0.2f, 0.1f);
            var turned = Quaternion.Euler(20f, -35f, 10f);
            QueueController(m_Right, moved, turned, grip: 1f);
            var target = Rig.Origin.CameraFloorOffsetObject.transform.TransformPoint(moved);
            yield return WaitUntil(() => Vector3.Distance(Root.Right.Pose.position, target) < Millimetre, "hand moved");
            yield return WaitFrames(2);
            var now = Holdable.Relative(Root.Right.Pose, new Pose(holdable.transform.position, holdable.transform.rotation));
            Assert.That(Vector3.Distance(now.position, offset.position), Is.LessThan(Millimetre), "object follows the hand within 1 mm");
            Assert.That(Quaternion.Angle(now.rotation, offset.rotation), Is.LessThan(0.1f), "object turns with the hand");
            Assert.That(Vector3.Distance(holdable.transform.position, home.position), Is.GreaterThan(0.1f), "object left its cradle");

            // Release: it eases home over ~0.35 s and the controller model comes back.
            QueueController(m_Right, moved, turned, grip: 0f);
            yield return WaitUntil(() => !holdable.IsHeld, "released");
            Assert.That(released, Is.EqualTo(1));
            Assert.That(holdable.IsReturning, Is.True, "returning home");
            Assert.That(Rig.RightControllerModel.activeSelf, Is.True, "controller model shown after release");
            float start = Time.time;
            yield return WaitUntil(() => !holdable.IsReturning, "back home");
            Assert.That(Time.time - start, Is.InRange(Holdable.DefaultReturnSeconds - 0.1f, Holdable.DefaultReturnSeconds + 0.2f), "return time");
            Assert.That(Vector3.Distance(holdable.transform.position, home.position), Is.LessThan(Millimetre), "home position");
            Assert.That(Quaternion.Angle(holdable.transform.rotation, home.rotation), Is.LessThan(0.1f), "home rotation");
            Object.Destroy(holdable.gameObject);
        }

        [UnityTest]
        public IEnumerator Holdable_FarRayCannotSelect_ButCanTakeAPlainInteractable()
        {
            yield return SetUpControllers();
            var interactor = RightInteractor();
            var origin = interactor.farInteractionCaster.effectiveCastOrigin;
            var at = origin.position + origin.forward * 0.6f;   // inside the 1 m far reach, far outside the near sphere
            var holdable = CreateInteractable<Holdable>("Far Holdable", at, Vector3.one * 0.08f);
            yield return WaitFrames(3);
            Assert.That(Physics.Raycast(origin.position, origin.forward, out var hit, 1f) && hit.collider.gameObject == holdable.gameObject, Is.True,
                "the far ray points at the holdable");

            QueueController(m_Right, k_RightStart, Quaternion.identity, grip: 1f);
            yield return WaitFrames(10);
            Assert.That(holdable.isSelected || holdable.isHovered, Is.False, "far ray neither hovers nor selects a Holdable");
            QueueController(m_Right, k_RightStart, Quaternion.identity, grip: 0f);
            yield return WaitFrames(3);
            Object.Destroy(holdable.gameObject);
            yield return null;

            // Control: a plain XRI interactable at the same spot is far-selectable (the ray works and reaches it).
            var plain = CreateInteractable<XRSimpleInteractable>("Far Simple", at, Vector3.one * 0.08f);
            yield return WaitFrames(3);
            QueueController(m_Right, k_RightStart, Quaternion.identity, grip: 1f);
            yield return WaitUntil(() => plain.isSelected, "plain interactable far-selected");
            QueueController(m_Right, k_RightStart, Quaternion.identity, grip: 0f);
            yield return WaitUntil(() => !plain.isSelected, "plain interactable released");
            Object.Destroy(plain.gameObject);
        }

        [UnityTest]
        public IEnumerator GripControl_TwistReportsSignedUnwrappedAngle()
        {
            yield return SetUpControllers();
            var space = Rig.Origin.CameraFloorOffsetObject.transform;
            var handStart = space.TransformPoint(k_RightStart);
            const float radius = 0.08f;
            // The control's axis is world +Y through a point 8 cm to the left of the hand (a wheel gripped at its rim).
            var axisPoint = handStart - new Vector3(radius, 0f, 0f);
            var wheel = new GameObject("Test Wheel");
            wheel.SetActive(false);
            wheel.transform.position = axisPoint;                       // origin on the axis, as GripControl expects
            var rim = new GameObject("Rim").AddComponent<BoxCollider>();
            rim.size = new Vector3(0.04f, 0.04f, 0.04f);
            rim.transform.SetParent(wheel.transform, false);
            rim.transform.localPosition = new Vector3(radius, 0f, 0f);  // under the hand
            var control = wheel.AddComponent<GripControl>();
            control.interactionManager = Rig.InteractionManager;
            control.TwistAxis = Vector3.up;
            wheel.SetActive(true);
            yield return WaitFrames(3);

            QueueController(m_Right, k_RightStart, Quaternion.identity, grip: 1f);
            yield return WaitUntil(() => control.IsHeld, "wheel gripped");
            Assert.That(control.Holder, Is.SameAs(Root.Right));

            IEnumerator TurnTo(float deg)
            {
                var q = Quaternion.AngleAxis(deg, Vector3.up);
                var world = axisPoint + q * new Vector3(radius, 0f, 0f);
                var tracking = WorldToTracking(world, q);
                QueueController(m_Right, tracking.position, tracking.rotation, grip: 1f);
                yield return WaitUntil(() => Vector3.Distance(Root.Right.Pose.position, world) < Millimetre, $"hand at {deg} degrees");
                yield return null;
            }
            for (int i = 1; i <= 10; i++) yield return TurnTo(i * 6f);
            Assert.That(control.TwistSinceGrabDeg, Is.EqualTo(60.0).Within(0.5), "turned +60 degrees about +Y");
            for (int i = 1; i <= 25; i++) yield return TurnTo(60f - i * 10f);
            Assert.That(control.TwistSinceGrabDeg, Is.EqualTo(-190.0).Within(0.5), "back through zero to -190 degrees, unwrapped");

            var last = WorldToTracking(Root.Right.Pose.position, Root.Right.Pose.rotation);
            QueueController(m_Right, last.position, last.rotation, grip: 0f);
            yield return WaitUntil(() => !control.IsHeld, "wheel released");
            Object.Destroy(wheel);
        }
    }
}
