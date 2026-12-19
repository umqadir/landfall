using System;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace Landfall.Play
{
    /// <summary>
    /// Something the player picks up and carries (sextant, a sight slip, a pencil). Selection is XRI's (near only,
    /// see <see cref="KitInteraction"/>), but the motion is ours: while held the object follows the holding hand rigidly,
    /// updated in the interaction manager's Dynamic, Late and before-render phases so it never lags or jitters; on
    /// release it eases back to its home pose (its cradle) over <see cref="ReturnSeconds"/>. No Rigidbody, no physics,
    /// never dropped.
    /// <para>Setup: build the GameObject inactive under its cradle (the home pose is its local pose there when it
    /// wakes, or call <see cref="SetHome"/>), add primitive colliders, add the component, set
    /// <see cref="XRBaseInteractable.interactionManager"/> to Rig.InteractionManager, configure, then activate.</para>
    /// <para>Subclass or set <see cref="OverridePose"/> to take over the pose while still held (the sextant at the eye).</para>
    /// </summary>
    public class Holdable : XRBaseInteractable
    {
        public enum GripMode
        {
            /// <summary>Keep the hand-to-object offset captured at the moment of the grab.</summary>
            CaptureOffset,
            /// <summary>Snap to <see cref="AuthoredGrip"/>: where the hand anchor sits in the object's local frame.</summary>
            AuthoredGrip,
        }

        /// <summary>Default return time to the cradle after release, seconds.</summary>
        public const float DefaultReturnSeconds = 0.35f;

        /// <summary>How the object sits in the hand. Default <see cref="GripMode.CaptureOffset"/>.</summary>
        public GripMode Mode { get; set; } = GripMode.CaptureOffset;

        /// <summary>For <see cref="GripMode.AuthoredGrip"/>: the hand anchor's pose in the object's local frame while held.</summary>
        public Pose AuthoredGrip { get; set; } = Pose.identity;

        /// <summary>Seconds to ease back home after release (0 = jump).</summary>
        public float ReturnSeconds { get; set; } = DefaultReturnSeconds;

        /// <summary>Hide the holding hand's controller model while held (default true).</summary>
        public bool HideControllerWhileHeld { get; set; } = true;

        /// <summary>Grab/Release sounds and light haptics (default true).</summary>
        public bool Feedback { get; set; } = true;

        /// <summary>Optional pose override while held: return a world pose to place the object there instead of following
        /// the hand (still counts as held), or null to follow the hand. Called in every update phase.</summary>
        public Func<HandInput, Pose?> OverridePose { get; set; }

        /// <summary>Cradle transform the home pose is relative to (null: world). Defaults to the parent at Awake.</summary>
        public Transform HomeParent { get; private set; }

        /// <summary>Home pose relative to <see cref="HomeParent"/>.</summary>
        public Pose HomeLocalPose { get; private set; }

        public bool IsHeld => Holder != null;
        public HandInput Holder { get; private set; }

        /// <summary>True while easing back to the cradle after a release.</summary>
        public bool IsReturning { get; private set; }

        /// <summary>The object's pose in the holder's anchor frame (from the grab, or the inverse of AuthoredGrip).</summary>
        public Pose HandOffset { get; private set; } = Pose.identity;

        public event Action<HandInput> Grabbed;
        public event Action<HandInput> Released;

        bool m_HomeSet;
        float m_ReturnTime;
        Pose m_ReturnFrom;

        protected override void Awake()
        {
            base.Awake();
            selectMode = InteractableSelectMode.Single;
            if (!m_HomeSet) SetHome(transform.parent, new Pose(transform.localPosition, transform.localRotation));
        }

        /// <summary>Sets the cradle: the object returns to <paramref name="localPose"/> in <paramref name="parent"/>.</summary>
        public void SetHome(Transform parent, Pose localPose)
        {
            HomeParent = parent;
            HomeLocalPose = localPose;
            m_HomeSet = true;
        }

        /// <summary>Current home pose in world space.</summary>
        public Pose HomeWorldPose => HomeParent != null
            ? new Pose(HomeParent.TransformPoint(HomeLocalPose.position), HomeParent.rotation * HomeLocalPose.rotation)
            : HomeLocalPose;

        public override bool IsSelectableBy(IXRSelectInteractor interactor)
        {
            if (!base.IsSelectableBy(interactor)) return false;
            if (interactorsSelecting.Contains(interactor)) return true; // keep a selection even when the pose is overridden
            return KitInteraction.IsNearInteractor(interactor, this);
        }

        public override bool IsHoverableBy(IXRHoverInteractor interactor) =>
            base.IsHoverableBy(interactor) && KitInteraction.IsNearInteractor(interactor, this);

        protected override void OnSelectEntered(SelectEnterEventArgs args)
        {
            base.OnSelectEntered(args);
            var hand = InstrumentsRoot.Instance != null ? InstrumentsRoot.Instance.HandFor(args.interactorObject) : null;
            if (hand == null)
            {
                Debug.LogWarning($"Holdable '{name}': no HandInput owns interactor '{args.interactorObject?.transform.name}'; not following.", this);
                return;
            }
            if (Holder != null && Holder != hand) EndHold(Holder, feedback: false);
            BeginHold(hand);
        }

        protected override void OnSelectExited(SelectExitEventArgs args)
        {
            base.OnSelectExited(args);
            if (Holder == null || !Holder.Owns(args.interactorObject)) return;
            if (isSelected && InstrumentsRoot.Instance != null)
            {
                var other = InstrumentsRoot.Instance.HandFor(interactorsSelecting[0]);
                if (other != null && other != Holder)
                {
                    EndHold(Holder, feedback: false);
                    BeginHold(other);
                    return;
                }
            }
            EndHold(Holder, feedback: Feedback);
        }

        void BeginHold(HandInput hand)
        {
            Holder = hand;
            IsReturning = false;
            var handPose = hand.Pose;
            HandOffset = Mode == GripMode.AuthoredGrip ? Inverse(AuthoredGrip) : Relative(handPose, new Pose(transform.position, transform.rotation));
            if (HideControllerWhileHeld) hand.SetControllerModelVisible(false);
            if (Feedback)
            {
                hand.Pulse(0.18f, 0.03f);
                InstrumentAudio.PlayIfAvailable(InstrumentSound.Grab, transform.position);
            }
            OnGrabbed(hand);
            Grabbed?.Invoke(hand);
            ApplyHeldPose();
        }

        void EndHold(HandInput hand, bool feedback)
        {
            Holder = null;
            if (HideControllerWhileHeld) hand.SetControllerModelVisible(true);
            m_ReturnFrom = new Pose(transform.position, transform.rotation);
            m_ReturnTime = 0f;
            IsReturning = true;
            if (feedback)
            {
                hand.Pulse(0.10f, 0.02f);
                InstrumentAudio.PlayIfAvailable(InstrumentSound.Release, transform.position);
            }
            OnReleased(hand);
            Released?.Invoke(hand);
        }

        /// <summary>Hook for subclasses, called after the hold starts (before <see cref="Grabbed"/>).</summary>
        protected virtual void OnGrabbed(HandInput hand) { }

        /// <summary>Hook for subclasses, called after the hold ends (before <see cref="Released"/>).</summary>
        protected virtual void OnReleased(HandInput hand) { }

        /// <summary>Subclass alternative to <see cref="OverridePose"/>: return true and a world pose to place the object.</summary>
        protected virtual bool TryGetOverridePose(HandInput holder, out Pose worldPose)
        {
            var p = OverridePose?.Invoke(holder);
            worldPose = p ?? default;
            return p.HasValue;
        }

        public override void ProcessInteractable(XRInteractionUpdateOrder.UpdatePhase updatePhase)
        {
            base.ProcessInteractable(updatePhase);
            switch (updatePhase)
            {
                case XRInteractionUpdateOrder.UpdatePhase.Dynamic:
                    if (IsReturning) m_ReturnTime += Time.deltaTime;
                    UpdatePose();
                    break;
                case XRInteractionUpdateOrder.UpdatePhase.Late:
                case XRInteractionUpdateOrder.UpdatePhase.OnBeforeRender:
                    UpdatePose();
                    break;
            }
        }

        void UpdatePose()
        {
            if (Holder != null) ApplyHeldPose();
            else if (IsReturning) ApplyReturnPose();
        }

        void ApplyHeldPose()
        {
            if (TryGetOverridePose(Holder, out var over))
            {
                transform.SetPositionAndRotation(over.position, over.rotation);
                return;
            }
            var p = Compose(Holder.Pose, HandOffset);
            transform.SetPositionAndRotation(p.position, p.rotation);
        }

        void ApplyReturnPose()
        {
            var home = HomeWorldPose;
            float t = ReturnSeconds > 0f ? m_ReturnTime / ReturnSeconds : 1f;
            if (t >= 1f)
            {
                transform.SetPositionAndRotation(home.position, home.rotation);
                IsReturning = false;
                return;
            }
            float e = KitInteraction.Ease(t);
            transform.SetPositionAndRotation(Vector3.LerpUnclamped(m_ReturnFrom.position, home.position, e),
                Quaternion.SlerpUnclamped(m_ReturnFrom.rotation, home.rotation, e));
        }

        protected override void OnDisable()
        {
            if (Holder != null && HideControllerWhileHeld) Holder.SetControllerModelVisible(true);
            Holder = null;
            base.OnDisable();
        }

        /// <summary>a then b: b expressed in a's frame, mapped to world.</summary>
        public static Pose Compose(Pose a, Pose b) => new Pose(a.position + a.rotation * b.position, a.rotation * b.rotation);

        /// <summary>The pose that maps <paramref name="frame"/> to <paramref name="world"/>: world expressed in frame.</summary>
        public static Pose Relative(Pose frame, Pose world)
        {
            var inv = Quaternion.Inverse(frame.rotation);
            return new Pose(inv * (world.position - frame.position), inv * world.rotation);
        }

        public static Pose Inverse(Pose p)
        {
            var inv = Quaternion.Inverse(p.rotation);
            return new Pose(inv * -p.position, inv);
        }
    }
}
