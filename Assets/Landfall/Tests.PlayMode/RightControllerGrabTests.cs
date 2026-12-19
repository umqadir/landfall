using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.XR.Interaction.Toolkit.Inputs;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace Landfall.PlayModeTests
{
    /// <summary>
    /// Example of driving the rig with simulated controller input: grip on the simulated right controller goes through
    /// the rig's "XRI Right Interaction/Select" action to the right controller's Near-Far Interactor, which grabs a
    /// test cube, carries it while the controller moves, and lets go when the grip is released.
    /// </summary>
    public sealed class RightControllerGrabTests : MainSceneFixture
    {
        // Controller poses in tracking space (metres from the XR Origin's Camera Offset): in front of a standing player.
        static readonly Vector3 k_RightStart = new Vector3(0.2f, 1.0f, 0.35f);
        static readonly Vector3 k_RightMove = new Vector3(-0.15f, 0.2f, 0.25f);
        static readonly Vector3 k_LeftParked = new Vector3(-0.5f, 1.0f, 0.1f); // well away from the cube

        const float CubeSize = 0.06f;
        const float PositionTolerance = 0.01f; // metres
        const int SettleFrames = 3;

        [UnityTest]
        public IEnumerator RightGrip_GrabsMovesAndReleasesInteractable()
        {
            SpawnSimulator();
            yield return WaitForSimulatedDevices();
            TakeOverSimulatedControllers();
            var rightDevice = SimulatedController(right: true);
            var leftDevice = SimulatedController(right: false);
            var rotation = Quaternion.identity;

            QueueControllerState(leftDevice, k_LeftParked, rotation, gripPressed: false);
            QueueControllerState(rightDevice, k_RightStart, rotation, gripPressed: false);
            var modality = Rig.Origin.GetComponent<XRInputModalityManager>();
            Assert.That(modality, Is.Not.Null, "XRInputModalityManager on the XR Origin");
            var rightController = modality.rightController.transform;
            var cameraOffset = Rig.Origin.CameraFloorOffsetObject.transform;
            yield return WaitUntil(() => modality.rightController.activeInHierarchy
                                         && Near(rightController.position, cameraOffset.TransformPoint(k_RightStart)),
                "right controller active and at its start pose");

            var interactor = modality.rightController.GetComponentsInChildren<NearFarInteractor>().SingleOrDefault();
            Assert.That(interactor, Is.Not.Null, "one Near-Far Interactor under the right controller");
            Assert.That(interactor.isActiveAndEnabled, Is.True, "right Near-Far Interactor is active");

            var grab = CreateGrabCube(interactor.nearInteractionCaster.effectiveCastOrigin.position);
            yield return WaitFrames(SettleFrames);
            Assert.That(grab.isSelected, Is.False, "cube is not selected before the grip is pressed");

            // Grip: device -> action -> interactor -> interactable.
            QueueControllerState(rightDevice, k_RightStart, rotation, gripPressed: true);
            yield return WaitUntil(() => grab.isSelected, "cube selected after pressing the right grip");
            Assert.That(rightDevice.gripButton.isPressed, Is.True, "simulated right controller reports the grip button pressed");
            Assert.That(interactor.selectInput.ReadIsPerformed(), Is.True, "right interactor's select input is performed");
            Assert.That(grab.interactorsSelecting, Is.EquivalentTo(new[] { interactor }), "cube is selected by the right Near-Far Interactor only");
            yield return WaitFrames(SettleFrames);

            // Move: the cube keeps its offset from the controller.
            var controllerAtGrab = rightController.position;
            var cubeAtGrab = grab.transform.position;
            var expectedMove = cameraOffset.TransformVector(k_RightMove);
            QueueControllerState(rightDevice, k_RightStart + k_RightMove, rotation, gripPressed: true);
            yield return WaitUntil(() => Near(rightController.position, controllerAtGrab + expectedMove), "right controller moved");
            yield return WaitFrames(SettleFrames);
            Assert.That(grab.isSelected, Is.True, "cube still selected while the grip is held");
            AssertNear(cubeAtGrab + expectedMove, grab.transform.position, "cube position after the controller moved");

            // Release: the cube is let go and stops following.
            QueueControllerState(rightDevice, k_RightStart + k_RightMove, rotation, gripPressed: false);
            yield return WaitUntil(() => !grab.isSelected, "cube released after letting go of the right grip");
            Assert.That(interactor.hasSelection, Is.False, "right interactor has no selection after release");
            var cubeAtRelease = grab.transform.position;
            QueueControllerState(rightDevice, k_RightStart, rotation, gripPressed: false);
            yield return WaitUntil(() => Near(rightController.position, controllerAtGrab), "right controller moved back");
            yield return WaitFrames(SettleFrames);
            AssertNear(cubeAtRelease, grab.transform.position, "released cube stays where it was let go");

            Object.Destroy(grab.gameObject);
        }

        // A small kinematic cube that snaps to the hand without easing, so positions can be compared exactly.
        static XRGrabInteractable CreateGrabCube(Vector3 position)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.SetActive(false);
            go.name = "Test Grab Cube";
            go.transform.SetPositionAndRotation(position, Quaternion.identity);
            go.transform.localScale = Vector3.one * CubeSize;
            var body = go.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;
            var grab = go.AddComponent<XRGrabInteractable>();
            grab.interactionManager = Rig.InteractionManager;
            grab.movementType = XRBaseInteractable.MovementType.Instantaneous;
            grab.attachEaseInTime = 0f;
            grab.throwOnDetach = false;
            go.SetActive(true);
            return grab;
        }

        static bool Near(Vector3 a, Vector3 b) => Vector3.Distance(a, b) <= PositionTolerance;

        static void AssertNear(Vector3 expected, Vector3 actual, string what)
        {
            Assert.That(Vector3.Distance(expected, actual), Is.LessThanOrEqualTo(PositionTolerance),
                $"{what}: expected {expected:F3}, was {actual:F3}");
        }
    }
}
