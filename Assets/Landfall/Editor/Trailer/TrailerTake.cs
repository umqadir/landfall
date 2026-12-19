using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Landfall.App;
using Landfall.Common;
using Landfall.Play;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Simulation;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace Landfall.Editor.Trailer
{
    /// <summary>What one simulated controller does this frame. Pose in BoatRoot space.</summary>
    public sealed class SimHand
    {
        public Vector3 Position;
        public Quaternion Rotation = Quaternion.identity;
        public float Grip, Trigger;
        public Vector2 Stick;
        public bool Primary, Secondary;

        public void Pose(Vector3 position, Quaternion rotation) { Position = position; Rotation = rotation; }
        public void Release() { Grip = Trigger = 0f; Stick = Vector2.zero; Primary = Secondary = false; }
    }

    /// <summary>
    /// One take in play mode: the game's objects, the head and both controllers as the shot wants them this frame (sent
    /// to the XR Interaction Simulator's devices as Input System state events, as the PlayMode tests do), the free
    /// camera's pose, and the audible and visible events noted against the recorded frame.
    /// </summary>
    public sealed class Take
    {
        public const int Fps = 60;

        public readonly TrailerShot Shot;
        public Rig Rig { get; private set; }
        public World World { get; private set; }
        public Transform Boat { get; private set; }
        public InstrumentsRoot Instruments { get; private set; }
        public DeskRoot Desk { get; private set; }
        public SextantDevice Sextant { get; private set; }
        public Voyage Voyage { get; private set; }
        public SkyGrab SkyGrab { get; private set; }
        public IScopeOptics Scope => Bootstrap.Instance.Sky.Scope;

        /// <summary>Head (the eye) in BoatRoot space.</summary>
        public Vector3 HeadPosition = new Vector3(0f, 1.6f, 0f);
        public Quaternion HeadRotation = Quaternion.identity;
        public readonly SimHand Left = new SimHand(), Right = new SimHand();

        /// <summary>Free camera (views of kind Camera), BoatRoot space, vertical field of view in degrees.</summary>
        public Vector3 CamPosition;
        public Quaternion CamRotation = Quaternion.identity;
        public float CamFov = 60f;

        /// <summary>Recorded frame the inputs being sent belong to; negative while preparing.</summary>
        public int Frame { get; internal set; } = -1;
        public float T => Frame / (float)Fps;

        public readonly List<(int frame, string evt, string detail)> Events = new List<(int, string, string)>();

        XRSimulatedHMD m_Hmd;
        XRSimulatedController m_LeftDevice, m_RightDevice;
        Vector3 m_LeftCast, m_RightCast;
        int m_LastSights;
        bool m_HadFix, m_Dragging, m_LampOn, m_AtEye;
        readonly List<int> m_PendingChimes = new List<int>();

        public Take(TrailerShot shot) => Shot = shot;

        public static readonly Vector3 LeftParked = new Vector3(-0.42f, 0.62f, -0.12f), RightParked = new Vector3(0.42f, 0.62f, -0.12f);

        /// <summary>True once the scene, the simulator's devices and the controllers are up.</summary>
        internal bool TryBind()
        {
            var boot = Bootstrap.Instance;
            if (boot == null || World.Instance == null || InstrumentsRoot.Instance == null) return false;
            var sim = XRInteractionSimulator.instance;
            m_Hmd = InputSystem.GetDevice<XRSimulatedHMD>();
            m_LeftDevice = InputSystem.GetDevice<XRSimulatedController>(UnityEngine.InputSystem.CommonUsages.LeftHand);
            m_RightDevice = InputSystem.GetDevice<XRSimulatedController>(UnityEngine.InputSystem.CommonUsages.RightHand);
            if (sim == null || m_Hmd == null || m_LeftDevice == null || m_RightDevice == null) return false;
            sim.enabled = false;   // its Update would overwrite the state sent here

            Rig = boot.Rig;
            World = World.Instance;
            Boat = World.BoatRoot;
            Instruments = InstrumentsRoot.Instance;
            Desk = boot.Play.Desk;
            Sextant = Instruments.Sextant as SextantDevice;
            Voyage = Voyage.Instance;
            SkyGrab = UnityEngine.Object.FindAnyObjectByType<SkyGrab>();
            Left.Pose(LeftParked, Quaternion.Euler(60f, 0f, 0f));
            Right.Pose(RightParked, Quaternion.Euler(60f, 0f, 0f));

            Instruments.Audio.Played += OnPlayed;
            World.HighlightChanged += OnHighlight;
            if (Sextant != null) Sextant.SightMarked += _ => Note("mark");
            Desk.Navigator.SightsChanged += OnSights;
            Desk.Navigator.FixChanged += OnFix;
            if (Voyage != null) Voyage.Bell.Struck += () => Note("bell");
            m_LastSights = Desk.Navigator.Sights.Count;
            m_HadFix = Desk.Navigator.HasFix;
            m_LampOn = Play.Boat.Instance != null && Play.Boat.Instance.LampLevel > 0.02f;
            return true;
        }

        internal void Unbind()
        {
            if (Instruments != null && Instruments.Audio != null) Instruments.Audio.Played -= OnPlayed;
            if (World != null) World.HighlightChanged -= OnHighlight;
        }

        // ---------------------------------------------------------------- events

        public void Note(string evt, string detail = null)
        {
            if (Frame >= 0) Events.Add((Frame, evt, detail));
        }

        void OnPlayed(InstrumentSound sound, Vector3 position, float volume)
        {
            switch (sound)
            {
                case InstrumentSound.Detent: Note("detent"); break;
                case InstrumentSound.Tick: Note("tick"); break;
                case InstrumentSound.WheelClick: Note("wheel-click"); break;
                case InstrumentSound.Seat: Note("seat"); break;
                case InstrumentSound.Lever: Note("lever"); break;
                case InstrumentSound.Grab: Note("grab-object"); break;
                case InstrumentSound.Release: Note("release-object"); break;
                case InstrumentSound.ShadeFlip: Note("shade"); break;
                case InstrumentSound.Mark: m_PendingChimes.Add(Frame); break;   // the sight's tone, the bell or the wake cue
            }
        }

        void OnHighlight()
        {
            var h = World.Highlight;
            if (h.Kind != SkyTargetKind.None) Note("pick", World.Name(h));
        }

        void OnSights()
        {
            int n = Desk.Navigator.Sights.Count;
            if (n > m_LastSights) Note("slip", Desk.Navigator.Sights[n - 1].Name);
            m_LastSights = n;
        }

        void OnFix()
        {
            var nav = Desk.Navigator;
            if (nav.HasFix && !m_HadFix) Note("fix", $"{nav.Fix.LatDeg:F4} {nav.Fix.LonDeg:F4}");
            m_HadFix = nav.HasFix;
        }

        /// <summary>Per frame, after the game's frame: states that have no event of their own.</summary>
        internal void Poll()
        {
            bool dragging = SkyGrab != null && SkyGrab.DraggingHand != null;
            if (dragging != m_Dragging) Note(dragging ? "grab-start" : "grab-end");
            m_Dragging = dragging;
            bool lamp = Play.Boat.Instance != null && Play.Boat.Instance.LampLevel > 0.02f;
            if (lamp && !m_LampOn) Note("lamp");
            m_LampOn = lamp;
            bool eye = Sextant != null && Sextant.AtEye;
            if (!eye && m_AtEye) Note("unseat");
            m_AtEye = eye;
            // A Mark tone in a frame with no sight and no bell is the voyage's wake cue.
            foreach (int f in m_PendingChimes)
                if (f >= 0 && !Events.Any(e => e.frame == f && (e.evt == "mark" || e.evt == "bell"))) Events.Add((f, "cue-chime", null));
            m_PendingChimes.Clear();
        }

        // ---------------------------------------------------------------- frames

        public Vector3 ToWorld(Vector3 boatPoint) => Boat.TransformPoint(boatPoint);
        public Vector3 ToBoat(Vector3 worldPoint) => Boat.InverseTransformPoint(worldPoint);
        public Vector3 DirToBoat(Vector3 worldDir) => Boat.InverseTransformDirection(worldDir);
        public Quaternion RotToWorld(Quaternion boatRot) => Boat.rotation * boatRot;
        public Quaternion RotToBoat(Quaternion worldRot) => Quaternion.Inverse(Boat.rotation) * worldRot;

        /// <summary>Direction of a sky target in BoatRoot space.</summary>
        public Vector3 SkyDir(SkyTarget t) => DirToBoat(World.Direction(t));

        Transform Space => Rig.Origin.CameraFloorOffsetObject.transform;

        /// <summary>Where the controller must be (BoatRoot space) for its near-grab point to be at a world point.</summary>
        public Vector3 GripAt(HandSide side, Vector3 worldPoint, Quaternion boatRotation)
        {
            var cast = side == HandSide.Left ? m_LeftCast : m_RightCast;
            return ToBoat(worldPoint - RotToWorld(boatRotation) * cast);
        }

        /// <summary>Measures each controller's near-grab point in its own frame (controllers must be tracked).</summary>
        internal void MeasureCastOffsets()
        {
            m_LeftCast = CastOffset(Rig.LeftController);
            m_RightCast = CastOffset(Rig.RightController);
        }

        static Vector3 CastOffset(GameObject controller)
        {
            if (controller == null) return Vector3.zero;
            var interactor = controller.GetComponentsInChildren<NearFarInteractor>(true).FirstOrDefault();
            if (interactor == null) return Vector3.zero;
            var t = controller.transform;
            return Quaternion.Inverse(t.rotation) * (interactor.nearInteractionCaster.effectiveCastOrigin.position - t.position);
        }

        /// <summary>Sends the head and both controllers to the simulated devices; processed in the next frame.</summary>
        internal void Send()
        {
            var space = Space;
            var inv = Quaternion.Inverse(space.rotation);
            var hp = space.InverseTransformPoint(ToWorld(HeadPosition));
            var hr = inv * RotToWorld(HeadRotation);
            var s = new XRSimulatedHMDState();
            s.Reset();
            s.isTracked = true;
            s.trackingState = (int)(InputTrackingState.Position | InputTrackingState.Rotation);
            s.centerEyePosition = s.devicePosition = s.leftEyePosition = s.rightEyePosition = hp;
            s.centerEyeRotation = s.deviceRotation = s.leftEyeRotation = s.rightEyeRotation = hr;
            InputSystem.QueueStateEvent(m_Hmd, s);
            SendHand(m_LeftDevice, Left, space, inv);
            SendHand(m_RightDevice, Right, space, inv);
        }

        void SendHand(XRSimulatedController device, SimHand h, Transform space, Quaternion inv)
        {
            var c = new XRSimulatedControllerState();
            c.Reset();
            c.isTracked = true;
            c.trackingState = (int)(InputTrackingState.Position | InputTrackingState.Rotation);
            c.devicePosition = space.InverseTransformPoint(ToWorld(h.Position));
            c.deviceRotation = inv * RotToWorld(h.Rotation);
            c.grip = h.Grip;
            c.trigger = h.Trigger;
            c.primary2DAxis = h.Stick;
            c.WithButton(ControllerButton.GripButton, h.Grip >= 0.5f);
            c.WithButton(ControllerButton.TriggerButton, h.Trigger >= 0.5f);
            c.WithButton(ControllerButton.PrimaryButton, h.Primary);
            c.WithButton(ControllerButton.SecondaryButton, h.Secondary);
            InputSystem.QueueStateEvent(device, c);
        }

        // ---------------------------------------------------------------- helpers for Prepare coroutines

        public static IEnumerator Frames(int n)
        {
            for (int i = 0; i < n; i++) yield return null;
        }

        public static IEnumerator Until(Func<bool> condition, string what, int maxFrames = 600)
        {
            for (int i = 0; !condition(); i++)
            {
                if (i >= maxFrames) throw new InvalidOperationException("trailer: timed out waiting for " + what);
                yield return null;
            }
        }
    }
}
