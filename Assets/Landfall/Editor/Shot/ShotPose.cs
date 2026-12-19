using System;
using System.Reflection;
using Landfall.App;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Inputs;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Simulation;

namespace Landfall.Editor
{
    // Shot pose: the player stands at the rig origin with the eye at --eye-height, looking along yaw/pitch. In mono the
    // XR Interaction Simulator's simulated HMD is put at that pose, so the head's TrackedPoseDriver (left enabled) moves
    // the camera, and both simulated controllers rest where the simulator itself starts them relative to the head
    // (0.1 m to the side, 0.05 m down, 0.3 m forward), turned with the head's yaw.
    public static partial class ShotHarness
    {
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        static readonly Vector3 s_LeftControllerOffset = new Vector3(-0.1f, -0.05f, 0.3f);
        static readonly Vector3 s_RightControllerOffset = new Vector3(0.1f, -0.05f, 0.3f);

        static FieldInfo SimField(string name) =>
            typeof(XRInteractionSimulator).GetField(name, Private)
            ?? throw new MissingFieldException(nameof(XRInteractionSimulator), name + " (XRI version changed?)");

        static (Vector3 position, Quaternion rotation) TargetPose(ShotSpec spec)
        {
            var origin = Bootstrap.Instance.Rig.Origin.transform.position;
            return (new Vector3(origin.x, origin.y + spec.eyeHeight, origin.z), Quaternion.Euler(-spec.pitch, spec.yaw, 0f));
        }

        // Writes the simulator's HMD and controller state; its Update applies them to the simulated devices.
        static void DriveSimulator(ShotSpec spec)
        {
            var sim = XRInteractionSimulator.instance;
            if (sim == null) throw new InvalidOperationException("the XR Interaction Simulator is not running");
            // Point-and-click aims the right controller at the mouse, whose position in a batch editor is arbitrary.
            sim.usePointAndClick = false;
            // The TrackedPoseDrivers write device poses into the camera's parent (the XR Origin's camera offset).
            var space = Bootstrap.Instance.Rig.HeadCamera.transform.parent;
            var (worldPos, worldRot) = TargetPose(spec);
            var inverse = Quaternion.Inverse(space.rotation);
            var pos = space.InverseTransformPoint(worldPos);
            var rot = inverse * worldRot;
            var heading = inverse * Quaternion.Euler(0f, spec.yaw, 0f);

            var hmdField = SimField("m_HMDState");
            var hmd = (XRSimulatedHMDState)hmdField.GetValue(sim);
            hmd.centerEyePosition = hmd.devicePosition = hmd.leftEyePosition = hmd.rightEyePosition = pos;
            hmd.centerEyeRotation = hmd.deviceRotation = hmd.leftEyeRotation = hmd.rightEyeRotation = rot;
            hmdField.SetValue(sim, hmd);
            SimField("m_CenterEyeEuler").SetValue(sim, rot.eulerAngles);
            SetController(sim, "m_LeftControllerState", "m_LeftControllerEuler", pos + heading * s_LeftControllerOffset, heading);
            SetController(sim, "m_RightControllerState", "m_RightControllerEuler", pos + heading * s_RightControllerOffset, heading);
        }

        static void SetController(XRInteractionSimulator sim, string stateName, string eulerName, Vector3 position, Quaternion rotation)
        {
            var field = SimField(stateName);
            var state = (XRSimulatedControllerState)field.GetValue(sim);
            state.devicePosition = position;
            state.deviceRotation = rotation;
            field.SetValue(sim, state);
            SimField(eulerName).SetValue(sim, rotation.eulerAngles);
        }

        // --controllers off: hide the controller and hand objects the modality manager switches on.
        static void HideControllers()
        {
            foreach (var m in UnityEngine.Object.FindObjectsByType<XRInputModalityManager>(FindObjectsSortMode.None))
                foreach (var go in new[] { m.leftController, m.rightController, m.leftHand, m.rightHand })
                    if (go != null && go.activeSelf) go.SetActive(false);
        }

        // Fails the shot when the head camera is not where the shot put the player.
        static string PoseProblem(ShotSpec spec)
        {
            var head = Bootstrap.Instance.Rig.HeadCamera.transform;
            var (pos, rot) = TargetPose(spec);
            // cam.pos / cam.look replace the yaw/pitch/eye-height pose (see ShotHarness.ApplyPose).
            if (Landfall.Play.KitDebug.TryGetCameraPose(out var hookPosition, out var hookRotation))
            {
                pos = hookPosition;
                rot = hookRotation;
            }
            float d = Vector3.Distance(head.position, pos), a = Quaternion.Angle(head.rotation, rot);
            return d > 0.001f || a > 0.05f ? $"head camera is {d * 1000f:F1} mm / {a:F2} deg from the shot pose" : null;
        }
    }
}
