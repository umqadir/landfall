using System;
using System.Globalization;
using Landfall.Common;
using TMPro;
using UnityEngine;

namespace Landfall.Play
{
    /// <summary>
    /// The boxed marine chronometer on the chart table (model: tools/art/chronometer.py). Its hands and date window show
    /// <see cref="World.ChronometerTime"/>. Three controls on the box front:
    /// <list type="bullet">
    /// <item>The knurled wheel scrubs time (<see cref="World.ScrubTime"/>) and stops the clock. The gain grows with the
    /// wheel's speed, so a light touch moves seconds and a firm spin moves hours; released with speed it coasts.</item>
    /// <item>The lever: RUN sets <see cref="World.TimeScale"/> = 1, STOP sets it to 0. It follows the clock's state
    /// when nobody holds it (a scrub throws it to STOP).</item>
    /// <item>The small knob changes <see cref="World.ChronometerErrorSec"/> by one second per 30 degree detent;
    /// clockwise as the player sees it makes the chronometer fast.</item>
    /// </list>
    /// A quiet tick each chronometer second while it runs; a click per knob detent and per wheel notch.
    /// Debug key <c>chrono.scrub=&lt;seconds&gt;</c> scrubs through the wheel's path (stops the clock, turns the wheel,
    /// raises <see cref="TimeScrubbed"/>) each time it is set, including at start.
    /// </summary>
    public sealed class ChronometerDevice : MonoBehaviour
    {
        public const string ModelResource = "Instruments/Models/Chronometer";
        public const string KeyScrub = "chrono.scrub";

        /// <summary>Box footprint centre on the table top, BoatRoot space (P2.1 (0.44, 0.92, 0.70), 3 cm aft so the wheel
        /// and knob clear the sextant tray), and its yaw toward the player.</summary>
        public static readonly Vector3 TablePosition = new Vector3(0.44f, 0.92f, 0.73f);
        public const float TableYawDeg = 28f;

        /// <summary>Lever angles (local Euler z of the lever): RUN leans left, STOP leans right.</summary>
        public const float LeverRunDeg = 0f, LeverStopDeg = -50f;
        public const float KnobDetentDeg = 30f;
        public const float WheelNotchDeg = 10f;

        /// <summary>Wheel gain, chronometer seconds per degree of wheel turn, at angular speed <paramref name="degPerSec"/>:
        /// 0.2 s/deg for a slow turn (a light touch moves seconds), growing with the square of the speed (a firm
        /// spin at a turn per second moves about 20 s/deg).</summary>
        public static double WheelGain(double degPerSec)
        {
            double w = Math.Abs(degPerSec) / 40.0;
            return 0.2 * (1.0 + w * w);
        }

        /// <summary>Raised whenever the wheel (or the debug key) moves time: the seconds moved this frame.</summary>
        public event Action<double> TimeScrubbed;

        /// <summary>Raised when the knob changes the chronometer error: the new error in seconds (+ = fast).</summary>
        public event Action<double> ErrorChanged;

        public GripControl Wheel { get; private set; }
        public GripControl Lever { get; private set; }
        public GripControl Knob { get; private set; }

        /// <summary>The date window text (tests and screenshots).</summary>
        public TextMeshPro DateText { get; private set; }

        /// <summary>True while time is being scrubbed (wheel held or coasting).</summary>
        public bool Scrubbing => Wheel.IsHeld || m_Wheel.IsCoasting;

        InstrumentsRoot m_Root;
        Transform m_HourPivot, m_MinutePivot, m_SecondPivot, m_Hour24Pivot;
        Transform m_WheelVisual, m_LeverVisual, m_KnobVisual, m_Bowl;
        readonly Inertia1D m_Wheel = new Inertia1D { Friction = 3.0, Deceleration = 60.0, MinCoastSpeed = 30.0, MaxSpeed = 1440.0 };
        double m_WheelPending, m_WheelAngle, m_LastNotch;
        float m_LeverAngle = LeverRunDeg;
        double m_KnobRaw;
        int m_KnobDetent;
        long m_LastSecond = long.MinValue;
        string m_DateShown;

        public static ChronometerDevice Install(InstrumentsRoot root)
        {
            var go = new GameObject("Chronometer");
            go.SetActive(false); // the controls' colliders must exist before XRI wakes them
            go.transform.SetParent(root.BoatRoot, false);
            go.transform.SetLocalPositionAndRotation(TablePosition, Quaternion.Euler(0f, TableYawDeg, 0f));
            var prefab = Resources.Load<GameObject>(ModelResource);
            if (prefab == null) throw new InvalidOperationException($"ChronometerDevice: Resources/{ModelResource} is missing; run tools/art/build.sh chronometer.");
            var model = Instantiate(prefab, go.transform, false);
            model.name = prefab.name;
            var d = go.AddComponent<ChronometerDevice>();
            d.m_Root = root;
            d.Build(model.transform);
            go.SetActive(true);
            return d;
        }

        static Transform Find(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            throw new InvalidOperationException($"ChronometerDevice: node '{name}' not found in {ModelResource}.");
        }

        GripControl AddControl(Transform pivot, Vector3 axis)
        {
            var c = pivot.gameObject.AddComponent<GripControl>();
            c.interactionManager = m_Root.Rig.InteractionManager;
            c.TwistAxis = axis;
            return c;
        }

        void Build(Transform model)
        {
            m_HourPivot = Find(model, "HourPivot");
            m_MinutePivot = Find(model, "MinutePivot");
            m_SecondPivot = Find(model, "SecondPivot");
            m_Hour24Pivot = Find(model, "Hour24Pivot");
            m_Bowl = Find(model, "Bowl");
            m_WheelVisual = Find(model, "ScrubWheel");
            m_LeverVisual = Find(model, "RunLever");
            m_KnobVisual = Find(model, "ErrorKnob");

            // Wheel: axis local X; the collider covers the exposed half of the 80 mm wheel.
            var wheelPivot = Find(model, "WheelPivot");
            var wc = wheelPivot.gameObject.AddComponent<BoxCollider>();
            wc.center = new Vector3(0f, 0f, -0.018f);
            wc.size = new Vector3(0.022f, 0.080f, 0.044f);
            Wheel = AddControl(wheelPivot, Vector3.right);
            Wheel.HeldUpdate += c => m_WheelPending += c.TwistDeltaDeg;
            Wheel.Grabbed += _ => m_Wheel.BeginDrag();
            Wheel.Released += _ => m_Wheel.Release();

            // Lever: axis local Z (normal to the box front); the collider is the ball tip and rides on the lever.
            var tip = new GameObject("LeverTip").AddComponent<SphereCollider>();
            tip.transform.SetParent(m_LeverVisual, false);
            tip.transform.localPosition = new Vector3(-0.0169f, 0.0363f, -0.0068f);
            tip.radius = 0.013f;
            Lever = AddControl(Find(model, "LeverPivot"), Vector3.forward);
            Lever.HeldUpdate += OnLeverHeld;
            Lever.Released += _ => SetRunning(m_LeverAngle > 0.5f * (LeverRunDeg + LeverStopDeg));

            // Error knob: axis local Z, knob stands 15 mm out of the front.
            var knobPivot = Find(model, "ErrorKnobPivot");
            var kc = knobPivot.gameObject.AddComponent<SphereCollider>();
            kc.center = new Vector3(0f, 0f, -0.008f);
            kc.radius = 0.014f;
            Knob = AddControl(knobPivot, Vector3.forward);
            Knob.Grabbed += _ => m_KnobRaw = m_KnobDetent * KnobDetentDeg;
            Knob.HeldUpdate += OnKnobHeld;

            // Date: black on the white backing under the window, reading along +X, top toward 12 o'clock.
            DateText = KitText.CreateLabel(Find(model, "DateWindow"), "", 0.0052f, new Color(0.04f, 0.04f, 0.045f), name: "Date");
            DateText.transform.SetLocalPositionAndRotation(new Vector3(0f, -0.0021f, 0f), Quaternion.Euler(90f, 0f, 0f));
            DateText.fontStyle = FontStyles.Bold;
            DateText.characterSpacing = 4f;

            // RUN and STOP engraved on the lever's quadrant plate, each just inside its stop so the lever never hides
            // the word for where it rests. Plate-local: x right, y up, the face at z = 0 looking toward -Z.
            var plate = Find(model, "LeverPlate");
            EngraveOnPlate(plate, "RUN", -12.5f);
            EngraveOnPlate(plate, "STOP", 12.5f);
            DateText.GetComponent<MeshRenderer>().sortingOrder = -1; // under the crystal

            DebugHooks.Changed += OnHook;
            if (DebugHooks.TryGet(KeyScrub, out var v)) OnHook(KeyScrub, v);
        }

        // Along the arc at radius 26.5 mm, centred at angleDeg clockwise from straight up, reading left to right.
        static void EngraveOnPlate(Transform plate, string word, float angleDeg)
        {
            const float radius = 0.0265f;
            float a = angleDeg * Mathf.Deg2Rad;
            var label = KitText.CreateLabel(plate, word, 0.0022f, new Color(0.07f, 0.06f, 0.05f), name: word);
            label.transform.SetLocalPositionAndRotation(new Vector3(radius * Mathf.Sin(a), radius * Mathf.Cos(a), -0.0002f),
                Quaternion.Euler(0f, 0f, -angleDeg));
            label.fontStyle = FontStyles.Bold;
        }

        void OnDestroy() => DebugHooks.Changed -= OnHook;

        void OnHook(string key, string value)
        {
            if (!string.Equals(key, KeyScrub, StringComparison.OrdinalIgnoreCase)) return;
            if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) || seconds == 0.0) return;
            m_WheelAngle += seconds / WheelGain(0.0) % 360.0;
            Scrub(seconds);
        }

        // ------------------------------------------------------------------ controls

        void Scrub(double seconds)
        {
            var w = World.Instance;
            if (w == null || seconds == 0.0) return;
            if (w.TimeScale != 0.0) w.TimeScale = 0.0;
            w.ScrubTime(seconds);
            TimeScrubbed?.Invoke(seconds);
        }

        void OnLeverHeld(GripControl c)
        {
            float before = m_LeverAngle;
            m_LeverAngle = Mathf.Clamp(m_LeverAngle + (float)c.TwistDeltaDeg, LeverStopDeg, LeverRunDeg);
            float mid = 0.5f * (LeverRunDeg + LeverStopDeg);
            if ((before > mid) != (m_LeverAngle > mid)) SetRunning(m_LeverAngle > mid);
        }

        void SetRunning(bool run)
        {
            var w = World.Instance;
            if (w == null) return;
            double scale = run ? 1.0 : 0.0;
            if (w.TimeScale == scale) return;
            if (run) m_Wheel.Stop();
            w.TimeScale = scale;
            InstrumentAudio.PlayIfAvailable(InstrumentSound.Lever, m_LeverVisual.position);
            if (Lever.Holder != null) Lever.Holder.Pulse(0.35f, 0.03f);
        }

        void OnKnobHeld(GripControl c)
        {
            m_KnobRaw += c.TwistDeltaDeg;
            int detent = (int)Math.Round(m_KnobRaw / KnobDetentDeg);
            if (detent == m_KnobDetent) return;
            int steps = detent - m_KnobDetent;
            m_KnobDetent = detent;
            var w = World.Instance;
            if (w == null) return;
            w.ChronometerErrorSec -= steps; // positive twist is counter-clockwise as seen: the chronometer loses
            InstrumentAudio.PlayIfAvailable(InstrumentSound.Detent, m_KnobVisual.position);
            c.Holder?.Detent(0.8f);
            ErrorChanged?.Invoke(w.ChronometerErrorSec);
        }

        // ------------------------------------------------------------------ per frame

        void Update()
        {
            double dt = Time.deltaTime;

            // Wheel: hand twist while held, inertial coast after release. Time follows the wheel with a speed-dependent gain.
            double deg;
            if (Wheel.IsHeld)
            {
                deg = m_WheelPending;
                m_Wheel.Drag(deg, dt);
            }
            else deg = m_Wheel.Step(dt);
            m_WheelPending = 0.0;
            if (deg != 0.0 && dt > 0.0)
            {
                m_WheelAngle += deg;
                Scrub(deg * WheelGain(deg / dt));
            }
            double notch = Math.Floor(m_WheelAngle / WheelNotchDeg);
            if (notch != m_LastNotch)
            {
                if (deg != 0.0)
                {
                    InstrumentAudio.PlayIfAvailable(InstrumentSound.WheelClick, m_WheelVisual.position, 0.8f);
                    Wheel.Holder?.Detent(0.3f);
                }
                m_LastNotch = notch;
            }

            // Lever follows the clock when nobody holds it.
            var w = World.Instance;
            if (!Lever.IsHeld && w != null)
                m_LeverAngle = Mathf.MoveTowards(m_LeverAngle, w.TimeScale != 0.0 ? LeverRunDeg : LeverStopDeg, 360f * Time.deltaTime);

            // Knob springs to its detent when released.
            float knob = (float)(m_KnobDetent * KnobDetentDeg);
            if (Knob.IsHeld) knob += 0.35f * (float)(m_KnobRaw - m_KnobDetent * KnobDetentDeg);

            m_WheelVisual.localRotation = Quaternion.Euler((float)(m_WheelAngle % 360.0), 0f, 0f);
            m_LeverVisual.localRotation = Quaternion.Euler(0f, 0f, m_LeverAngle - LeverRunDeg);
            m_KnobVisual.localRotation = Quaternion.Euler(0f, 0f, knob);
        }

        void LateUpdate()
        {
            var w = World.Instance;
            if (w == null) return;
            var t = w.ChronometerTime;

            // The escapement beats half seconds; the hands move with it.
            long halfBeats = t.Ticks / (TimeSpan.TicksPerSecond / 2);
            double s = (halfBeats % 120) * 0.5;
            double m = t.Minute + s / 60.0;
            double h = t.Hour + m / 60.0;
            m_SecondPivot.localRotation = Quaternion.Euler(0f, (float)(6.0 * s), 0f);
            m_MinutePivot.localRotation = Quaternion.Euler(0f, (float)(6.0 * m), 0f);
            m_HourPivot.localRotation = Quaternion.Euler(0f, (float)(30.0 * (h % 12.0)), 0f);
            m_Hour24Pivot.localRotation = Quaternion.Euler(0f, (float)(15.0 * h), 0f);

            string date = t.ToString("dd MMM", CultureInfo.InvariantCulture).ToUpperInvariant();
            if (date != m_DateShown) DateText.text = m_DateShown = date;

            long second = t.Ticks / TimeSpan.TicksPerSecond;
            if (second == m_LastSecond + 1 && w.TimeScale > 0.0 && !Scrubbing)
                InstrumentAudio.PlayIfAvailable(InstrumentSound.Tick, m_Bowl.position, 0.6f);
            m_LastSecond = second;
        }
    }
}
