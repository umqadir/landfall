using System;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace Landfall.Play
{
    /// <summary>
    /// A fixed control the hand grips and moves without it leaving its mount: a wheel, lever, knob or drum. Near-only
    /// XRI selection (see <see cref="KitInteraction"/>); while held it reports the holding hand's pose in this
    /// control's local frame every frame, and the feature turns that into a twist (<see cref="TwistAboutAxis"/>) or a
    /// slide (<see cref="SlideAlong"/>) and moves its own parts.
    /// <para>Put this component on a transform that does NOT move with the control (the fixed mount or axle frame,
    /// origin on the rotation axis), and rotate a child visual: otherwise the control's own motion feeds back into the
    /// hand's local pose.</para>
    /// <para>Values are refreshed once per frame in the interaction manager's Dynamic phase (before feature Update), then
    /// <see cref="HeldUpdate"/> is raised.</para>
    /// </summary>
    public class GripControl : XRBaseInteractable
    {
        /// <summary>Hand distance from the axis (metres) below which twist comes from hand rotation only; at twice this
        /// distance it comes from hand position around the axis only (a wheel rim, a lever end); blended in between.</summary>
        public const float DefaultPositionRadius = 0.03f;

        /// <summary>Local axis for <see cref="TwistSinceGrabDeg"/> and <see cref="TwistDeltaDeg"/> (default +Y).</summary>
        public Vector3 TwistAxis { get; set; } = Vector3.up;

        /// <summary>Local direction for <see cref="SlideSinceGrab"/> and <see cref="SlideDelta"/> (default +Z).</summary>
        public Vector3 SlideAxis { get; set; } = Vector3.forward;

        public float PositionRadius { get; set; } = DefaultPositionRadius;

        /// <summary>Hide the holding hand's controller model while held (default false: the hand stays visible on a wheel).</summary>
        public bool HideControllerWhileHeld { get; set; }

        /// <summary>Light haptic and grab/release sounds (default true).</summary>
        public bool Feedback { get; set; } = true;

        public bool IsHeld => Holder != null;
        public HandInput Holder { get; private set; }

        /// <summary>Hand anchor pose in this control's local frame, this frame.</summary>
        public Pose HandLocalPose { get; private set; }
        /// <summary>Hand anchor pose in this control's local frame, previous frame (equal to the current one on the grab frame).</summary>
        public Pose PreviousHandLocalPose { get; private set; }
        /// <summary>Hand anchor pose in this control's local frame at the grab.</summary>
        public Pose GrabHandLocalPose { get; private set; }

        /// <summary>Signed twist about <see cref="TwistAxis"/> this frame, degrees (positive = Unity rotation sense about the axis).</summary>
        public double TwistDeltaDeg { get; private set; }
        /// <summary>Unwrapped twist about <see cref="TwistAxis"/> since the grab, degrees.</summary>
        public double TwistSinceGrabDeg { get; private set; }
        /// <summary>Displacement along <see cref="SlideAxis"/> this frame, metres.</summary>
        public float SlideDelta { get; private set; }
        /// <summary>Displacement along <see cref="SlideAxis"/> since the grab, metres.</summary>
        public float SlideSinceGrab { get; private set; }

        public event Action<HandInput> Grabbed;
        public event Action<HandInput> Released;
        /// <summary>Raised every frame while held, after the values above were refreshed.</summary>
        public event Action<GripControl> HeldUpdate;

        protected override void Awake()
        {
            base.Awake();
            selectMode = InteractableSelectMode.Single;
        }

        public override bool IsSelectableBy(IXRSelectInteractor interactor)
        {
            if (!base.IsSelectableBy(interactor)) return false;
            if (interactorsSelecting.Contains(interactor)) return true;
            return KitInteraction.IsNearInteractor(interactor, this);
        }

        public override bool IsHoverableBy(IXRHoverInteractor interactor) =>
            base.IsHoverableBy(interactor) && KitInteraction.IsNearInteractor(interactor, this);

        protected override void OnSelectEntered(SelectEnterEventArgs args)
        {
            base.OnSelectEntered(args);
            var hand = InstrumentsRoot.Instance != null ? InstrumentsRoot.Instance.HandFor(args.interactorObject) : null;
            if (hand == null) return;
            if (Holder != null && Holder != hand) End(false);
            Holder = hand;
            HandLocalPose = PreviousHandLocalPose = GrabHandLocalPose = LocalHandPose();
            TwistDeltaDeg = TwistSinceGrabDeg = 0;
            SlideDelta = SlideSinceGrab = 0f;
            if (HideControllerWhileHeld) hand.SetControllerModelVisible(false);
            if (Feedback)
            {
                hand.Pulse(0.15f, 0.025f);
                InstrumentAudio.PlayIfAvailable(InstrumentSound.Grab, transform.position, 0.6f);
            }
            Grabbed?.Invoke(hand);
        }

        protected override void OnSelectExited(SelectExitEventArgs args)
        {
            base.OnSelectExited(args);
            if (Holder != null && Holder.Owns(args.interactorObject) && !isSelected) End(Feedback);
        }

        void End(bool feedback)
        {
            var hand = Holder;
            Holder = null;
            if (HideControllerWhileHeld) hand.SetControllerModelVisible(true);
            if (feedback) hand.Pulse(0.08f, 0.02f);
            Released?.Invoke(hand);
        }

        protected override void OnDisable()
        {
            if (Holder != null && HideControllerWhileHeld) Holder.SetControllerModelVisible(true);
            Holder = null;
            base.OnDisable();
        }

        public override void ProcessInteractable(XRInteractionUpdateOrder.UpdatePhase updatePhase)
        {
            base.ProcessInteractable(updatePhase);
            if (updatePhase != XRInteractionUpdateOrder.UpdatePhase.Dynamic || Holder == null) return;
            PreviousHandLocalPose = HandLocalPose;
            HandLocalPose = LocalHandPose();
            TwistDeltaDeg = TwistAboutAxis(TwistAxis, PreviousHandLocalPose, HandLocalPose, PositionRadius);
            TwistSinceGrabDeg += TwistDeltaDeg;
            SlideDelta = SlideAlong(SlideAxis, HandLocalPose) - SlideAlong(SlideAxis, PreviousHandLocalPose);
            SlideSinceGrab = SlideAlong(SlideAxis, HandLocalPose) - SlideAlong(SlideAxis, GrabHandLocalPose);
            HeldUpdate?.Invoke(this);
        }

        Pose LocalHandPose()
        {
            var hand = Holder.Pose;
            var inv = Quaternion.Inverse(transform.rotation);
            var s = transform.lossyScale;
            var local = inv * (hand.position - transform.position);
            return new Pose(new Vector3(local.x / s.x, local.y / s.y, local.z / s.z), inv * hand.rotation);
        }

        /// <summary>
        /// Signed angle (degrees, positive in Unity's rotation sense about <paramref name="axis"/>) the hand turned about
        /// <paramref name="axis"/> between two poses in the control's local frame, the axis passing through the local
        /// origin. Combines the twist of the hand's rotation (swing-twist decomposition) with the angle the hand's position
        /// swept around the axis, weighted by its distance from the axis: rotation only within
        /// <paramref name="positionRadius"/>, position only beyond twice that. Use it with per-frame poses and sum the
        /// results: each step is wrapped to (-180, 180], so the running sum is unwrapped and never jumps.
        /// </summary>
        public static double TwistAboutAxis(Vector3 axis, Pose previous, Pose current, float positionRadius = DefaultPositionRadius)
        {
            var a = axis.normalized;

            // Rotation part: twist component of the delta rotation about the axis.
            var delta = current.rotation * Quaternion.Inverse(previous.rotation);
            if (delta.w < 0f) delta = new Quaternion(-delta.x, -delta.y, -delta.z, -delta.w);
            double rotDeg = 2.0 * Math.Atan2(Vector3.Dot(new Vector3(delta.x, delta.y, delta.z), a), delta.w) * (180.0 / Math.PI);

            // Position part: angle swept by the hand's projection on the plane normal to the axis.
            var u0 = Vector3.ProjectOnPlane(previous.position, a);
            var u1 = Vector3.ProjectOnPlane(current.position, a);
            float r = Mathf.Min(u0.magnitude, u1.magnitude);
            double posDeg = 0.0;
            if (r > 1e-5f)
                posDeg = Math.Atan2(Vector3.Dot(Vector3.Cross(u0, u1), a), Vector3.Dot(u0, u1)) * (180.0 / Math.PI);

            float w = positionRadius > 0f ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(positionRadius, 2f * positionRadius, r)) : 1f;
            return Wrap180(rotDeg * (1.0 - w) + posDeg * w);
        }

        /// <summary>Signed distance (metres) of the hand position along <paramref name="direction"/> from the local origin.</summary>
        public static float SlideAlong(Vector3 direction, Pose handLocal) => Vector3.Dot(handLocal.position, direction.normalized);

        static double Wrap180(double deg)
        {
            deg %= 360.0;
            if (deg > 180.0) deg -= 360.0;
            else if (deg <= -180.0) deg += 360.0;
            return deg;
        }
    }
}
