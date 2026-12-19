using System;
using System.Collections.Generic;
using Landfall.Common;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Inputs;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Haptics;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace Landfall.Play
{
    public enum HandSide { Left, Right }

    /// <summary>What drives a hand this frame.</summary>
    public enum HandModality { None, Controller, TrackedHand }

    /// <summary>One haptic request, as raised by <see cref="HandInput.Pulsed"/>.</summary>
    public readonly struct HapticPulse
    {
        public readonly float Amplitude;        // 0..1
        public readonly float DurationSeconds;
        public readonly bool Delivered;         // false with tracked hands or when no controller accepted it
        public HapticPulse(float amplitude, float duration, bool delivered) { Amplitude = amplitude; DurationSeconds = duration; Delivered = delivered; }
    }

    /// <summary>
    /// One hand of the player, controllers first, tracked hands second. Self-contained: it creates its own Input System
    /// actions bound by usage to <c>&lt;XRController&gt;{LeftHand|RightHand}</c> (real Quest controllers through
    /// OpenXR, XRSimulatedController in tests) and reads hand joints from the XR Hands subsystem. No scene wiring.
    /// Created by <see cref="InstrumentsRoot"/> as <see cref="InstrumentsRoot.Left"/> / <see cref="InstrumentsRoot.Right"/>.
    /// Runs early (execution order -200), so values are fresh in every feature's Update.
    /// <para><b>Property meaning per modality</b> (controller / tracked hand):</para>
    /// <list type="bullet">
    /// <item><see cref="Grip"/>, <see cref="GripPressed"/>: grip squeeze / index-thumb pinch strength and pinch (with hysteresis).</item>
    /// <item><see cref="Trigger"/>, <see cref="TriggerPressed"/>: index trigger / the same pinch.</item>
    /// <item><see cref="Thumbstick"/>, <see cref="ThumbstickClick"/>, <see cref="PrimaryButton"/> (A/X),
    /// <see cref="SecondaryButton"/> (B/Y): controller only / always zero and false.</item>
    /// <item><see cref="IsPointing"/>: false / index extended with middle and ring curled (with hysteresis).</item>
    /// <item><see cref="Pose"/>: the rig's hand anchor (Rig.LeftHand / RightHand), which follows XRI's "XRI Left/Right
    /// Position/Rotation": the controller pose / the tracked hand device pose.</item>
    /// <item><see cref="AimRay"/>: the OpenXR pointer (aim) pose when the runtime provides one, else along the hand
    /// anchor's forward / the XR Hands or Meta aim pose when available, else from the wrist through the index knuckle
    /// (along the index finger while pointing).</item>
    /// <item><see cref="Pulse"/>: controller vibration / no device effect (the event still fires).</item>
    /// </list>
    /// </summary>
    [DefaultExecutionOrder(-200)]
    public sealed class HandInput : MonoBehaviour
    {
        /// <summary>Pinch closes below this thumb-index tip distance and opens above <see cref="PinchOpenDistance"/> (metres).</summary>
        public const float PinchCloseDistance = 0.015f;
        public const float PinchOpenDistance = 0.030f;
        /// <summary>Controller button threshold for <see cref="GripPressed"/> / <see cref="TriggerPressed"/> fallback.</summary>
        public const float PressThreshold = 0.55f;
        public const float ReleaseThreshold = 0.35f;

        public HandSide Side { get; private set; }
        public bool IsLeft => Side == HandSide.Left;
        public Rig Rig { get; private set; }

        /// <summary>The rig's hand anchor: Rig.LeftHand or Rig.RightHand. Never deactivated.</summary>
        public Transform Anchor { get; private set; }

        /// <summary>The XRI controller object of this hand (holds the controller model and haptic player), or null.</summary>
        public GameObject Controller { get; private set; }

        public HandModality Modality { get; private set; }
        public bool IsTracked => Modality != HandModality.None;

        public float Grip { get; private set; }
        public bool GripPressed { get; private set; }
        public bool GripPressedThisFrame { get; private set; }
        public bool GripReleasedThisFrame { get; private set; }
        public float Trigger { get; private set; }
        public bool TriggerPressed { get; private set; }
        public bool TriggerPressedThisFrame { get; private set; }
        public bool TriggerReleasedThisFrame { get; private set; }
        public Vector2 Thumbstick { get; private set; }
        public bool ThumbstickClick { get; private set; }
        public bool PrimaryButton { get; private set; }
        public bool PrimaryPressedThisFrame { get; private set; }
        public bool SecondaryButton { get; private set; }
        public bool SecondaryPressedThisFrame { get; private set; }

        /// <summary>Tracked hands: thumb and index tips together (hysteresis). Always false with controllers.</summary>
        public bool IsPinching { get; private set; }
        /// <summary>Tracked hands: 0 open .. 1 touching. Zero with controllers.</summary>
        public float PinchStrength { get; private set; }
        /// <summary>Tracked hands: index extended, middle and ring curled (hysteresis). Always false with controllers.</summary>
        public bool IsPointing { get; private set; }

        /// <summary>World pose of the hand anchor, read live from its transform: call it again in
        /// Application.onBeforeRender (or <see cref="BeforeRender"/>) for the late-latched pose.</summary>
        public Pose Pose => new Pose(Anchor.position, Anchor.rotation);

        /// <summary>World-space aim ray (origin, unit direction), recomputed on every read from the latest poses.</summary>
        public Ray AimRay => ComputeAimRay();

        /// <summary>Number of <see cref="Pulse"/> calls since start (tests assert haptics with this).</summary>
        public int HapticPulseCount { get; private set; }
        /// <summary>The last pulse requested.</summary>
        public HapticPulse LastPulse { get; private set; }
        /// <summary>Raised for every <see cref="Pulse"/>, delivered to a device or not.</summary>
        public event Action<HandInput, HapticPulse> Pulsed;

        /// <summary>Raised from Application.onBeforeRender after the input system's before-render pose update: re-read
        /// <see cref="Pose"/> / <see cref="AimRay"/> here and move anything drawn at the hand.</summary>
        public event Action<HandInput> BeforeRender;

        InputAction m_Grip, m_GripButton, m_Trigger, m_TriggerButton, m_Stick, m_StickClick, m_Primary, m_Secondary, m_Tracked;
        InputAction m_ControllerAimPosition, m_ControllerAimRotation, m_HandAimPosition, m_HandAimRotation;
        readonly List<InputAction> m_Actions = new List<InputAction>();
        HapticImpulsePlayer m_Haptics;
        GameObject m_ControllerModel;
        static readonly List<XRHandSubsystem> s_HandSubsystems = new List<XRHandSubsystem>();
        bool m_PrevGrip, m_PrevTrigger;

        /// <summary>Creates the hand under <paramref name="parent"/>. Called by InstrumentsRoot.Install.</summary>
        public static HandInput Create(Rig rig, HandSide side, Transform parent)
        {
            var go = new GameObject(side + " HandInput");
            go.transform.SetParent(parent, false);
            go.SetActive(false);
            var h = go.AddComponent<HandInput>();
            h.Rig = rig;
            h.Side = side;
            h.Anchor = side == HandSide.Left ? rig.LeftHand : rig.RightHand;
            h.Controller = side == HandSide.Left ? rig.LeftController : rig.RightController;
            h.m_ControllerModel = side == HandSide.Left ? rig.LeftControllerModel : rig.RightControllerModel;
            if (h.Controller != null) h.m_Haptics = h.Controller.GetComponentInChildren<HapticImpulsePlayer>(true);
            h.CreateActions();
            go.SetActive(true);
            return h;
        }

        void CreateActions()
        {
            string hand = Side == HandSide.Left ? "{LeftHand}" : "{RightHand}";
            string c = "<XRController>" + hand + "/";
            InputAction Make(string name, InputActionType type, string expected, params string[] paths)
            {
                var a = new InputAction(Side + " " + name, type, expectedControlType: expected);
                foreach (var p in paths) a.AddBinding(p);
                m_Actions.Add(a);
                return a;
            }
            m_Grip = Make("Grip", InputActionType.Value, "Axis", c + "{Grip}");
            m_GripButton = Make("Grip Pressed", InputActionType.Button, "Button", c + "{GripButton}");
            m_Trigger = Make("Trigger", InputActionType.Value, "Axis", c + "{Trigger}");
            m_TriggerButton = Make("Trigger Pressed", InputActionType.Button, "Button", c + "{TriggerButton}");
            m_Stick = Make("Thumbstick", InputActionType.Value, "Vector2", c + "{Primary2DAxis}");
            m_StickClick = Make("Thumbstick Click", InputActionType.Button, "Button", c + "{Primary2DAxisClick}");
            m_Primary = Make("Primary", InputActionType.Button, "Button", c + "{PrimaryButton}");
            m_Secondary = Make("Secondary", InputActionType.Button, "Button", c + "{SecondaryButton}");
            m_Tracked = Make("Is Tracked", InputActionType.PassThrough, "Button", c + "isTracked");
            m_ControllerAimPosition = Make("Controller Aim Position", InputActionType.PassThrough, "Vector3", c + "pointerPosition");
            m_ControllerAimRotation = Make("Controller Aim Rotation", InputActionType.PassThrough, "Quaternion", c + "pointerRotation");
            m_HandAimPosition = Make("Hand Aim Position", InputActionType.PassThrough, "Vector3",
                "<MetaAimHand>" + hand + "/devicePosition", "<HandInteraction>" + hand + "/pointer/position", "<XRHandDevice>" + hand + "/aimPosition");
            m_HandAimRotation = Make("Hand Aim Rotation", InputActionType.PassThrough, "Quaternion",
                "<MetaAimHand>" + hand + "/deviceRotation", "<HandInteraction>" + hand + "/pointer/rotation", "<XRHandDevice>" + hand + "/aimRotation");
        }

        void OnEnable()
        {
            foreach (var a in m_Actions) a.Enable();
            Application.onBeforeRender += OnBeforeRender;
        }

        void OnDisable()
        {
            foreach (var a in m_Actions) a.Disable();
            Application.onBeforeRender -= OnBeforeRender;
        }

        void OnDestroy()
        {
            foreach (var a in m_Actions) a.Dispose();
            m_Actions.Clear();
        }

        void OnBeforeRender() => BeforeRender?.Invoke(this);

        void Update()
        {
            bool controller = m_Tracked.controls.Count > 0 && m_Tracked.IsPressed();
            var handSubsystem = HandSubsystem();
            bool hand = !controller && handSubsystem != null && TrackedHand(handSubsystem).isTracked;
            Modality = controller ? HandModality.Controller : hand ? HandModality.TrackedHand : HandModality.None;

            if (Modality == HandModality.TrackedHand) UpdateTrackedHand(TrackedHand(handSubsystem));
            else UpdateController();

            GripPressedThisFrame = GripPressed && !m_PrevGrip;
            GripReleasedThisFrame = !GripPressed && m_PrevGrip;
            TriggerPressedThisFrame = TriggerPressed && !m_PrevTrigger;
            TriggerReleasedThisFrame = !TriggerPressed && m_PrevTrigger;
            m_PrevGrip = GripPressed;
            m_PrevTrigger = TriggerPressed;
        }

        void UpdateController()
        {
            Grip = m_Grip.ReadValue<float>();
            Trigger = m_Trigger.ReadValue<float>();
            GripPressed = m_GripButton.controls.Count > 0 ? m_GripButton.IsPressed() : Hysteresis(GripPressed, Grip);
            TriggerPressed = m_TriggerButton.controls.Count > 0 ? m_TriggerButton.IsPressed() : Hysteresis(TriggerPressed, Trigger);
            Thumbstick = m_Stick.ReadValue<Vector2>();
            ThumbstickClick = m_StickClick.IsPressed();
            PrimaryButton = m_Primary.IsPressed();
            PrimaryPressedThisFrame = m_Primary.WasPressedThisFrame();
            SecondaryButton = m_Secondary.IsPressed();
            SecondaryPressedThisFrame = m_Secondary.WasPressedThisFrame();
            IsPinching = false;
            PinchStrength = 0f;
            IsPointing = false;
        }

        static bool Hysteresis(bool was, float value) => was ? value > ReleaseThreshold : value > PressThreshold;

        void UpdateTrackedHand(XRHand hand)
        {
            Thumbstick = Vector2.zero;
            ThumbstickClick = PrimaryButton = SecondaryButton = PrimaryPressedThisFrame = SecondaryPressedThisFrame = false;
            if (TryJoint(hand, XRHandJointID.ThumbTip, out var thumb) && TryJoint(hand, XRHandJointID.IndexTip, out var index))
            {
                float d = Vector3.Distance(thumb, index);
                IsPinching = IsPinching ? d < PinchOpenDistance : d < PinchCloseDistance;
                PinchStrength = Mathf.Clamp01((0.07f - d) / (0.07f - PinchCloseDistance));
            }
            else
            {
                IsPinching = false;
                PinchStrength = 0f;
            }
            Grip = Trigger = PinchStrength;
            GripPressed = TriggerPressed = IsPinching;
            IsPointing = DetectPointing(hand, IsPointing);
        }

        // Index straight and the middle and ring fingertips close to the palm, relative to each finger's own length.
        static bool DetectPointing(XRHand hand, bool was)
        {
            if (!TryJoint(hand, XRHandJointID.Palm, out var palm)) return false;
            float indexStraight = Straightness(hand, XRHandJointID.IndexProximal, XRHandJointID.IndexIntermediate, XRHandJointID.IndexDistal, XRHandJointID.IndexTip);
            float middleReach = Reach(hand, palm, XRHandJointID.MiddleProximal, XRHandJointID.MiddleIntermediate, XRHandJointID.MiddleDistal, XRHandJointID.MiddleTip);
            float ringReach = Reach(hand, palm, XRHandJointID.RingProximal, XRHandJointID.RingIntermediate, XRHandJointID.RingDistal, XRHandJointID.RingTip);
            if (indexStraight < 0f || middleReach < 0f || ringReach < 0f) return false;
            return was
                ? indexStraight > 0.85f && middleReach < 0.85f && ringReach < 0.85f
                : indexStraight > 0.93f && middleReach < 0.70f && ringReach < 0.70f;
        }

        // Chord / path length from the knuckle to the tip: 1 for a straight finger. -1 when not tracked.
        static float Straightness(XRHand hand, XRHandJointID a, XRHandJointID b, XRHandJointID c, XRHandJointID d)
        {
            if (!TryJoint(hand, a, out var pa) || !TryJoint(hand, b, out var pb) || !TryJoint(hand, c, out var pc) || !TryJoint(hand, d, out var pd)) return -1f;
            float path = Vector3.Distance(pa, pb) + Vector3.Distance(pb, pc) + Vector3.Distance(pc, pd);
            return path > 1e-4f ? Vector3.Distance(pa, pd) / path : -1f;
        }

        // Palm-to-tip distance over the finger's length: above 1 extended, about 0.4 curled. -1 when not tracked.
        static float Reach(XRHand hand, Vector3 palm, XRHandJointID a, XRHandJointID b, XRHandJointID c, XRHandJointID d)
        {
            if (!TryJoint(hand, a, out var pa) || !TryJoint(hand, b, out var pb) || !TryJoint(hand, c, out var pc) || !TryJoint(hand, d, out var pd)) return -1f;
            float length = Vector3.Distance(pa, pb) + Vector3.Distance(pb, pc) + Vector3.Distance(pc, pd);
            return length > 1e-4f ? Vector3.Distance(palm, pd) / length : -1f;
        }

        // Joint position in tracking space (relative to the XR Origin's camera offset).
        static bool TryJoint(XRHand hand, XRHandJointID id, out Vector3 trackingPosition)
        {
            if (hand.GetJoint(id).TryGetPose(out var pose)) { trackingPosition = pose.position; return true; }
            trackingPosition = default;
            return false;
        }

        XRHand TrackedHand(XRHandSubsystem s) => Side == HandSide.Left ? s.leftHand : s.rightHand;

        static XRHandSubsystem HandSubsystem()
        {
            s_HandSubsystems.Clear();
            SubsystemManager.GetSubsystems(s_HandSubsystems);
            foreach (var s in s_HandSubsystems) if (s.running) return s;
            return null;
        }

        Transform TrackingSpace => Rig.Origin.CameraFloorOffsetObject != null ? Rig.Origin.CameraFloorOffsetObject.transform : Rig.Origin.transform;

        Ray ComputeAimRay()
        {
            var space = TrackingSpace;
            if (Modality == HandModality.Controller)
            {
                if (m_ControllerAimPosition.controls.Count > 0 && m_ControllerAimRotation.controls.Count > 0)
                    return new Ray(space.TransformPoint(m_ControllerAimPosition.ReadValue<Vector3>()),
                        space.rotation * (m_ControllerAimRotation.ReadValue<Quaternion>() * Vector3.forward));
                return new Ray(Anchor.position, Anchor.forward);
            }
            if (Modality == HandModality.TrackedHand)
            {
                var hs = HandSubsystem();
                if (hs != null)
                {
                    var hand = TrackedHand(hs);
                    if (IsPointing && TryJoint(hand, XRHandJointID.IndexProximal, out var knuckle) && TryJoint(hand, XRHandJointID.IndexTip, out var tip))
                        return new Ray(space.TransformPoint(tip), space.TransformDirection((tip - knuckle).normalized));
                    if (m_HandAimPosition.controls.Count > 0 && m_HandAimRotation.controls.Count > 0)
                        return new Ray(space.TransformPoint(m_HandAimPosition.ReadValue<Vector3>()),
                            space.rotation * (m_HandAimRotation.ReadValue<Quaternion>() * Vector3.forward));
                    if (TryJoint(hand, XRHandJointID.Wrist, out var wrist) && TryJoint(hand, XRHandJointID.IndexProximal, out var k))
                        return new Ray(space.TransformPoint(k), space.TransformDirection((k - wrist).normalized));
                }
            }
            return new Ray(Anchor.position, Anchor.forward);
        }

        // ------------------------------------------------------------------ haptics and visuals

        /// <summary>Vibrates this hand's controller. Amplitude 0..1, duration in seconds. With tracked hands nothing
        /// physical happens. Always counts in <see cref="HapticPulseCount"/> and raises <see cref="Pulsed"/>.</summary>
        public void Pulse(float amplitude, float durationSeconds)
        {
            amplitude = Mathf.Clamp01(amplitude);
            durationSeconds = Mathf.Max(0f, durationSeconds);
            bool delivered = Modality != HandModality.TrackedHand && m_Haptics != null && m_Haptics.isActiveAndEnabled
                             && m_Haptics.SendHapticImpulse(amplitude, durationSeconds);
            HapticPulseCount++;
            LastPulse = new HapticPulse(amplitude, durationSeconds, delivered);
            Pulsed?.Invoke(this, LastPulse);
        }

        /// <summary>A crisp detent tick (micrometer arcminute, wheel notch): short, light pulse. 0..1 strength.</summary>
        public void Detent(float strength = 1f) => Pulse(Mathf.Lerp(0.08f, 0.35f, Mathf.Clamp01(strength)), 0.012f);

        /// <summary>Shows or hides this hand's controller model (Holdables hide it while held).</summary>
        public void SetControllerModelVisible(bool visible)
        {
            if (m_ControllerModel != null && m_ControllerModel.activeSelf != visible) m_ControllerModel.SetActive(visible);
        }

        /// <summary>Whether the controller model is currently shown (false when the rig has none).</summary>
        public bool ControllerModelVisible => m_ControllerModel != null && m_ControllerModel.activeSelf;

        /// <summary>True when <paramref name="interactor"/> belongs to this hand (by XRI handedness, else by hierarchy).</summary>
        public bool Owns(IXRInteractor interactor)
        {
            if (interactor == null) return false;
            var handedness = interactor.handedness;
            if (handedness == InteractorHandedness.Left) return Side == HandSide.Left;
            if (handedness == InteractorHandedness.Right) return Side == HandSide.Right;
            var t = interactor.transform;
            return t != null && ((Controller != null && t.IsChildOf(Controller.transform)) || t.IsChildOf(Anchor));
        }
    }
}
