using System;
using System.Collections.Generic;
using Landfall.Common;
using Landfall.Core;
using UnityEngine;

namespace Landfall.Play
{
    /// <summary>The actions a ghost controller can demonstrate.</summary>
    public enum Gesture { None, PointAtStar, DragSky, TurnWheel, RollGlobe, RaiseSextant, TurnMicrometer, PullTrigger, TurnKnob, StrikeBell }

    /// <summary>
    /// The voyage's wordless "like this": when a beat has started and the player has not done its action for
    /// <see cref="FirstDelaySeconds"/>, a translucent copy of the rig's controller model performs the gesture once at the
    /// object it belongs to, then fades. It plays again only after <see cref="RepeatDelaySeconds"/> more, and never
    /// once the player has done that action in this beat. Beats ask for: 1 point at a star; 2 drag the sky or turn the
    /// chronometer wheel (shown in turn); 3 roll the globe; 4, 5, 7, 8 raise the sextant to the eye, then turn the
    /// micrometer, then pull the trigger to mark; 6 turn the error knob; 8 strike the bell once there is a fix.
    /// The parts the gesture uses (thumbstick, trigger) are drawn brighter and move.
    /// <para>Debug keys: <c>ghost=&lt;Gesture&gt;</c> plays that gesture over and over, whatever the beat;
    /// <c>ghost.t=&lt;0..1&gt;</c> holds it at that point of its play.</para>
    /// </summary>
    public sealed class GhostCue : MonoBehaviour
    {
        public const string KeyGhost = "ghost", KeyPhase = "ghost.t";
        public const float PlaySeconds = 3.4f;

        /// <summary>Idle time after a beat starts (or after the previous action) before the first showing, seconds.</summary>
        public float FirstDelaySeconds { get; set; } = 20f;
        /// <summary>Idle time after a showing before the next one, seconds.</summary>
        public float RepeatDelaySeconds { get; set; } = 45f;

        /// <summary>True while a ghost is playing.</summary>
        public bool IsShowing => m_Playing;
        /// <summary>The gesture playing, or None.</summary>
        public Gesture Current => m_Playing ? m_Gesture : Gesture.None;
        /// <summary>How many showings have started since the beat started.</summary>
        public int ShowCount { get; private set; }

        static readonly Color GhostColor = new Color(1f, 0.95f, 0.86f, 0.28f);
        static readonly Color AccentColor = new Color(1f, 0.82f, 0.55f, 0.85f);

        Voyage m_Voyage;
        PlayRoot m_Play;
        SkyGrab m_Grab;
        World m_World;
        Rig m_Rig;

        Transform m_Ghost, m_Stick, m_Trigger;
        Quaternion m_Stick0 = Quaternion.identity, m_Trigger0 = Quaternion.identity;
        Renderer[] m_BodyRenderers = Array.Empty<Renderer>(), m_StickRenderers = Array.Empty<Renderer>(), m_TriggerRenderers = Array.Empty<Renderer>();
        Material m_Body, m_Accent, m_RayMaterial;
        LineRenderer m_Ray;

        // Per beat.
        int m_Beat;
        readonly HashSet<Gesture> m_Done = new HashSet<Gesture>();
        readonly HashSet<Gesture> m_Shown = new HashSet<Gesture>();
        Gesture m_Want;
        float m_Since;
        bool m_AltWheel, m_WasHeld;
        double m_ReadingAtGrab;
        int m_SightCount;

        // Playing.
        bool m_Playing;
        Gesture m_Gesture;
        float m_T;
        Pose m_Rest;
        Vector3 m_A, m_B, m_Axis, m_Pivot;
        float m_Turn;

        public static GhostCue Install(Voyage voyage, PlayRoot play, Transform parent)
        {
            var go = new GameObject("Ghost cue");
            go.transform.SetParent(parent, false);
            var g = go.AddComponent<GhostCue>();
            g.m_Voyage = voyage;
            g.m_Play = play;
            g.m_Rig = play.Rig;
            g.m_World = World.Instance;
            g.Build();
            voyage.BeatStarted += g.OnBeatStarted;
            voyage.BeatCompleted += g.OnBeatCompleted;
            g.m_World.HighlightChanged += g.OnHighlight;
            g.m_World.PositionChanged += g.OnPosition;
            play.Desk.Navigator.SightsChanged += g.OnSights;
            voyage.Bell.Struck += g.OnBell;
            var chrono = play.Instruments != null ? play.Instruments.Chronometer : null;
            if (chrono != null) { chrono.TimeScrubbed += g.OnScrubbed; chrono.ErrorChanged += g.OnError; }
            return g;
        }

        void OnDestroy()
        {
            if (m_Voyage != null) { m_Voyage.BeatStarted -= OnBeatStarted; m_Voyage.BeatCompleted -= OnBeatCompleted; m_Voyage.Bell.Struck -= OnBell; }
            if (m_World != null) { m_World.HighlightChanged -= OnHighlight; m_World.PositionChanged -= OnPosition; }
            if (m_Play != null && m_Play.Desk != null) m_Play.Desk.Navigator.SightsChanged -= OnSights;
            var chrono = m_Play != null && m_Play.Instruments != null ? m_Play.Instruments.Chronometer : null;
            if (chrono != null) { chrono.TimeScrubbed -= OnScrubbed; chrono.ErrorChanged -= OnError; }
            foreach (var m in new[] { m_Body, m_Accent, m_RayMaterial }) if (m != null) Destroy(m);
        }

        // ---------------------------------------------------------------- the ghost controller

        // A copy of the rig's controller model (renderers only), posed as the grip pose is; a plain capsule without one.
        void Build()
        {
            m_Body = DemoKit.Material("Ghost controller", GhostColor, rim: 0.8f, queue: 3070);
            m_Accent = DemoKit.Material("Ghost controller (part in use)", AccentColor, rim: 0.3f, queue: 3071);
            m_RayMaterial = DemoKit.Material("Ghost ray", Color.white, queue: 3069);
            m_Ghost = new GameObject("Ghost controller").transform;
            m_Ghost.SetParent(transform, false);

            bool right = m_Rig != null && m_Rig.RightControllerModel != null;
            var source = m_Rig == null ? null : right ? m_Rig.RightControllerModel : m_Rig.LeftControllerModel;
            var hand = m_Rig == null ? null : right ? m_Rig.RightHand : m_Rig.LeftHand;
            if (source != null && hand != null)
            {
                var holder = new GameObject("Holder");
                holder.SetActive(false);   // nothing in the copy wakes while its scripts are stripped
                holder.transform.SetParent(m_Ghost, false);
                var copy = Instantiate(source, holder.transform, false);
                copy.name = "Model";
                foreach (var b in copy.GetComponentsInChildren<MonoBehaviour>(true)) DestroyImmediate(b);
                foreach (var c in copy.GetComponentsInChildren<Component>(true))
                    if (!(c is Transform) && !(c is MeshFilter) && !(c is Renderer)) DestroyImmediate(c);
                copy.transform.SetParent(m_Ghost, false);
                copy.transform.localPosition = hand.InverseTransformPoint(source.transform.position);
                copy.transform.localRotation = Quaternion.Inverse(hand.rotation) * source.transform.rotation;
                copy.transform.localScale = source.transform.lossyScale;
                copy.SetActive(true);
                Destroy(holder);
                foreach (var t in copy.GetComponentsInChildren<Transform>(true))
                {
                    if (m_Stick == null && string.Equals(t.name, "ThumbStick", StringComparison.OrdinalIgnoreCase)) m_Stick = t;
                    if (m_Trigger == null && string.Equals(t.name, "Trigger", StringComparison.OrdinalIgnoreCase)) m_Trigger = t;
                }
            }
            else
            {
                var capsule = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                Destroy(capsule.GetComponent<Collider>());
                capsule.name = "Model";
                capsule.transform.SetParent(m_Ghost, false);
                capsule.transform.localScale = new Vector3(0.04f, 0.05f, 0.04f);
                capsule.transform.localRotation = Quaternion.Euler(60f, 0f, 0f);
            }
            if (m_Stick != null) { m_Stick0 = m_Stick.localRotation; m_StickRenderers = m_Stick.GetComponentsInChildren<Renderer>(true); }
            if (m_Trigger != null) { m_Trigger0 = m_Trigger.localRotation; m_TriggerRenderers = m_Trigger.GetComponentsInChildren<Renderer>(true); }
            m_BodyRenderers = m_Ghost.GetComponentsInChildren<Renderer>(true);
            foreach (var r in m_BodyRenderers)
            {
                var mats = new Material[Mathf.Max(1, r.sharedMaterials.Length)];
                for (int i = 0; i < mats.Length; i++) mats[i] = m_Body;
                r.sharedMaterials = mats;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            }
            m_Ray = DemoKit.Line(transform, "Ghost ray", m_RayMaterial, 0.0015f);
            m_Ghost.gameObject.SetActive(false);
        }

        // ---------------------------------------------------------------- what has been done

        void OnBeatStarted(int beat)
        {
            m_Beat = beat;
            m_Done.Clear();
            m_Shown.Clear();
            ShowCount = 0;
            m_Want = Gesture.None;
            m_Since = Time.time;
            m_AltWheel = false;
            m_WasHeld = false;
            m_SightCount = m_Play.Desk.Navigator.Sights.Count;
            Stop();
        }

        void OnBeatCompleted(int beat) => Stop();

        void Did(Gesture g)
        {
            if (!m_Done.Add(g)) return;
            m_Since = Time.time;
            if (m_Playing && m_Gesture == g) Stop();
        }

        void OnHighlight() { if (m_World.Highlight != SkyTarget.None) Did(Gesture.PointAtStar); }
        void OnPosition() => Did(Gesture.RollGlobe);
        void OnScrubbed(double _) { Did(Gesture.TurnWheel); Did(Gesture.DragSky); }
        void OnError(double _) => Did(Gesture.TurnKnob);
        void OnBell() => Did(Gesture.StrikeBell);

        void OnSights()
        {
            int n = m_Play.Desk.Navigator.Sights.Count;
            if (n > m_SightCount) Did(Gesture.PullTrigger);
            m_SightCount = n;
        }

        void Poll()
        {
            if (m_Grab == null && m_Play.Instruments != null) m_Grab = m_Play.Instruments.GetComponentInChildren<SkyGrab>(true);
            var grab = m_Grab;
            var chrono = m_Play.Instruments != null ? m_Play.Instruments.Chronometer : null;
            if ((grab != null && grab.DraggingHand != null) || (chrono != null && chrono.Scrubbing)) { Did(Gesture.DragSky); Did(Gesture.TurnWheel); }
            if (chrono != null && chrono.Knob.IsHeld) Did(Gesture.TurnKnob);
            if (m_Play.Desk.Globe.IsRolling) Did(Gesture.RollGlobe);
            var sx = m_Voyage.Sextant;
            if (sx == null) return;
            if (sx.AtEye) Did(Gesture.RaiseSextant);
            if (!sx.Held) { m_WasHeld = false; return; }
            if (!m_WasHeld) { m_WasHeld = true; m_ReadingAtGrab = sx.ReadingDeg; }
            else if (sx.ReadingDeg != m_ReadingAtGrab) Did(Gesture.TurnMicrometer);
        }

        /// <summary>The gesture the current beat is waiting for, or None.</summary>
        Gesture Wanted()
        {
            switch (m_Beat)
            {
                case 1: return Gesture.PointAtStar;
                case 2: return m_Done.Contains(Gesture.DragSky) ? Gesture.None : m_AltWheel ? Gesture.TurnWheel : Gesture.DragSky;
                case 3: return Gesture.RollGlobe;
                case 6: return Gesture.TurnKnob;
                case 4: case 5: case 7: case 8:
                    if (m_Beat == 8 && m_Play.Desk.Navigator.HasFix && !m_Done.Contains(Gesture.StrikeBell)) return Gesture.StrikeBell;
                    foreach (var g in new[] { Gesture.RaiseSextant, Gesture.TurnMicrometer, Gesture.PullTrigger })
                        if (!m_Done.Contains(g)) return g;
                    return Gesture.None;
                default: return Gesture.None;
            }
        }

        // ---------------------------------------------------------------- per frame

        void Update()
        {
            if (m_World == null || m_Rig == null) return;
            if (DebugHooks.TryGet(KeyGhost, out var forced) && Enum.TryParse(forced, true, out Gesture g0) && g0 != Gesture.None)
            {
                if (!m_Playing || m_Gesture != g0) Play(g0);
                if (DebugHooks.TryGet(KeyPhase, out _)) m_T = Mathf.Clamp01((float)DebugHooks.GetDouble(KeyPhase, 0.5));
                else if (m_T >= 1f) m_T = 0f;
                Animate();
                if (!DebugHooks.TryGet(KeyPhase, out _)) m_T += Time.deltaTime / PlaySeconds;
                return;
            }

            if (m_Voyage.Beat != m_Beat) OnBeatStarted(m_Voyage.Beat);
            if (m_Beat == 0 || m_Voyage.IsTransitioning) { Stop(); return; }
            Poll();
            var want = Wanted();
            if (m_Done.Contains(want)) want = Gesture.None;
            if (want != m_Want) { m_Want = want; m_Since = Time.time; }
            if (!m_Playing && want != Gesture.None && !TargetAwake(want)) return;
            if (!m_Playing && want != Gesture.None
                && Time.time - m_Since >= (m_Shown.Contains(want) ? RepeatDelaySeconds : FirstDelaySeconds))
                Play(want);
            if (!m_Playing) return;
            m_T += Time.deltaTime / PlaySeconds;
            if (m_T >= 1f)
            {
                Stop();
                m_Since = Time.time;
                if (m_Beat == 2) m_AltWheel = !m_AltWheel;
                return;
            }
            Animate();
        }

        bool TargetAwake(Gesture g)
        {
            var chrono = m_Play.Instruments != null ? m_Play.Instruments.Chronometer : null;
            switch (g)
            {
                case Gesture.TurnWheel: case Gesture.TurnKnob: return chrono != null && chrono.isActiveAndEnabled;
                case Gesture.RollGlobe: return m_Play.Desk.Globe.isActiveAndEnabled;
                case Gesture.RaiseSextant: return Sextant != null && Sextant.isActiveAndEnabled;
                case Gesture.StrikeBell: return m_Voyage.Bell.isActiveAndEnabled;
                default: return true;
            }
        }

        SextantDevice Sextant => m_Play.Instruments != null ? m_Play.Instruments.Sextant as SextantDevice : null;

        void Stop()
        {
            m_Playing = false;
            m_Gesture = Gesture.None;
            if (m_Ghost != null && m_Ghost.gameObject.activeSelf) m_Ghost.gameObject.SetActive(false);
            if (m_Ray != null) m_Ray.enabled = false;
        }

        // ---------------------------------------------------------------- one showing

        Vector3 Head => m_Rig.Head.position;
        Vector3 Forward => Vector3.ProjectOnPlane(m_World.BoatRoot.forward, Vector3.up).normalized;
        Vector3 Right => Vector3.Cross(Vector3.up, Forward);

        // Captures where the gesture happens (objects, star, the hand's resting place) and starts it.
        void Play(Gesture g)
        {
            m_Gesture = g;
            m_Playing = true;
            m_T = 0f;
            ShowCount++;
            m_Shown.Add(g);
            var head = Head;
            m_Rest = new Pose(head + Forward * 0.32f + Right * 0.14f - Vector3.up * 0.40f, Quaternion.LookRotation(Forward - Vector3.up * 0.4f, Vector3.up));
            var chrono = m_Play.Instruments != null ? m_Play.Instruments.Chronometer : null;
            switch (g)
            {
                case Gesture.PointAtStar:
                    m_A = StarToShow();
                    break;
                case Gesture.DragSky:
                    m_A = Quaternion.AngleAxis(25f, Vector3.up) * Quaternion.AngleAxis(-38f, Right) * Forward;
                    m_Axis = SkyGrab.VisiblePole(m_World);
                    break;
                case Gesture.TurnWheel:
                case Gesture.TurnKnob:
                    if (chrono == null) { Stop(); return; }
                    var control = g == Gesture.TurnWheel ? chrono.Wheel.transform : chrono.Knob.transform;
                    m_Pivot = control.position;
                    m_Axis = control.TransformDirection(g == Gesture.TurnWheel ? Vector3.right : Vector3.forward).normalized;
                    // In front of the box face (its -Z), clear of the table: the wheel rolled upward across its exposed
                    // front, the knob twisted on its axis.
                    var front = -control.forward;
                    if (g == Gesture.TurnKnob) { m_A = m_Pivot + front * 0.05f; m_Turn = 90f; break; }
                    m_A = m_Pivot + front * 0.045f + Vector3.up * 0.035f;
                    m_Turn = (Quaternion.AngleAxis(50f, m_Axis) * (m_A - m_Pivot)).y > (m_A - m_Pivot).y ? 50f : -50f;
                    break;
                case Gesture.RollGlobe:
                    m_Pivot = m_Play.Desk.Globe.Centre;
                    m_A = m_Pivot + (Vector3.up * 0.8f - Forward * 0.6f).normalized * (Globe.Radius + 0.035f);
                    m_Axis = Right;
                    m_Turn = 40f;
                    break;
                case Gesture.RaiseSextant:
                    var sx = Sextant;
                    if (sx == null) { Stop(); return; }
                    m_A = sx.Body.transform.position + Vector3.up * 0.06f;
                    break;
                case Gesture.StrikeBell:
                    m_A = m_Voyage.Bell.transform.position + Vector3.up * 0.07f;
                    break;
            }
            m_Ghost.gameObject.SetActive(true);
        }

        // The brightest navigational star comfortably up in front of the player, else any one well up.
        Vector3 StarToShow()
        {
            SkyTarget best = SkyTarget.None;
            double bestMag = double.MaxValue;
            for (int pass = 0; pass < 2 && best == SkyTarget.None; pass++)
                for (int k = 0; k < NavStars.Count; k++)
                {
                    var t = SkyTarget.NavStar(k);
                    if (t == SkyTarget.None || !m_World.IsVisible(t)) continue;
                    var h = m_World.AltAz(t);
                    var d = m_World.Direction(t);
                    bool ahead = Vector3.Dot(Vector3.ProjectOnPlane(d, Vector3.up).normalized, Forward) > 0.3f;
                    if (h.AltApparent < 20.0 || h.AltApparent > 65.0 || (pass == 0 && !ahead)) continue;
                    double mag = m_World.Magnitude(t);
                    if (mag < bestMag) { bestMag = mag; best = t; }
                }
            return best != SkyTarget.None ? m_World.Direction(best) : Quaternion.AngleAxis(-35f, Right) * Forward;
        }

        // Pose and controls at m_T: approach (0 to 0.3), act (0.3 to 0.85), hold, with a fade at each end.
        void Animate()
        {
            float t = m_T;
            var head = Head;
            Pose pose = m_Rest;
            float grip = 0f, trigger = 0f;
            Vector2 stick = Vector2.zero;
            bool ray = false;
            Vector3 rayDir = Vector3.forward;
            float approach = DemoKit.Smooth(t / 0.3f);
            float act = DemoKit.Smooth((t - 0.38f) / 0.45f);

            switch (m_Gesture)
            {
                case Gesture.PointAtStar:
                {
                    var aim = new Pose(head + m_A * 0.45f + Right * 0.10f - Vector3.up * 0.12f, Quaternion.LookRotation(m_A, Vector3.up));
                    pose = Lerp(m_Rest, aim, DemoKit.Smooth(t / 0.4f));
                    ray = t > 0.35f; rayDir = m_A;
                    break;
                }
                case Gesture.DragSky:
                {
                    var d = Quaternion.AngleAxis(-28f * act, m_Axis) * m_A;
                    var aim = new Pose(head + d * 0.45f + Right * 0.10f - Vector3.up * 0.12f, Quaternion.LookRotation(d, Vector3.up));
                    pose = Lerp(m_Rest, aim, approach);
                    grip = Closed(t);
                    ray = t > 0.25f; rayDir = d;
                    break;
                }
                case Gesture.TurnWheel:
                case Gesture.TurnKnob:
                {
                    var turn = Quaternion.AngleAxis(m_Turn * act, m_Axis);
                    var at = m_Pivot + turn * (m_A - m_Pivot);
                    var hold = new Pose(at, turn * Quaternion.LookRotation(m_Pivot - m_A, Vector3.up));
                    pose = Lerp(m_Rest, hold, approach);
                    grip = Closed(t);
                    break;
                }
                case Gesture.RollGlobe:
                {
                    var turn = Quaternion.AngleAxis(m_Turn * act, m_Axis);
                    var at = m_Pivot + turn * (m_A - m_Pivot);
                    var hold = new Pose(at, Quaternion.LookRotation(m_Pivot - at, Forward));
                    pose = Lerp(m_Rest, hold, approach);
                    grip = Closed(t);
                    break;
                }
                case Gesture.RaiseSextant:
                {
                    var take = new Pose(m_A, Quaternion.LookRotation(Forward - Vector3.up * 0.6f, Vector3.up));
                    var eye = new Pose(head + m_Rig.Head.forward * 0.17f - Vector3.up * 0.04f, Quaternion.LookRotation(m_Rig.Head.forward, Vector3.up));
                    pose = t < 0.38f ? Lerp(m_Rest, take, approach) : Lerp(take, eye, act);
                    grip = t > 0.3f ? 1f : DemoKit.Smooth((t - 0.25f) / 0.05f);
                    break;
                }
                case Gesture.TurnMicrometer:
                case Gesture.PullTrigger:
                {
                    var h = m_Rig.Head;
                    pose = new Pose(h.position + h.forward * 0.33f + h.right * 0.11f - h.up * 0.17f, Quaternion.LookRotation(h.forward - h.up * 0.35f, h.up));
                    grip = 1f;
                    float u = Mathf.Clamp01((t - 0.2f) / 0.65f);
                    if (m_Gesture == Gesture.TurnMicrometer) stick = new Vector2(0.9f * Mathf.Sin(u * 4f * Mathf.PI), 0f);
                    else trigger = Mathf.Sin(Mathf.Clamp01((t - 0.35f) / 0.3f) * Mathf.PI);
                    break;
                }
                case Gesture.StrikeBell:
                {
                    var above = new Pose(m_A + Forward * -0.02f, Quaternion.LookRotation(Forward - Vector3.up * 1.2f, Vector3.up));
                    var down = new Pose(m_A - Vector3.up * 0.03f, above.rotation);
                    pose = t < 0.45f ? Lerp(m_Rest, above, DemoKit.Smooth(t / 0.45f)) : Lerp(above, down, Mathf.Sin(Mathf.Clamp01((t - 0.5f) / 0.25f) * Mathf.PI));
                    grip = t > 0.5f && t < 0.75f ? 1f : 0f;
                    break;
                }
            }

            m_Ghost.SetPositionAndRotation(pose.position, pose.rotation);
            if (m_Stick != null) m_Stick.localRotation = m_Stick0 * Quaternion.Euler(-stick.y * 30f, 0f, -stick.x * 30f);
            if (m_Trigger != null) m_Trigger.localRotation = m_Trigger0 * Quaternion.Euler(-15f * trigger, 0f, 0f);

            float fade = Mathf.Min(DemoKit.Smooth(t / 0.12f), DemoKit.Smooth((1f - t) / 0.15f));
            float strength = fade * (0.7f + 0.3f * grip);
            DemoKit.SetColor(m_Body, new Color(GhostColor.r, GhostColor.g, GhostColor.b, GhostColor.a * strength));
            DemoKit.SetColor(m_Accent, new Color(AccentColor.r, AccentColor.g, AccentColor.b, AccentColor.a * fade));
            SetAccent(m_StickRenderers, m_Gesture == Gesture.TurnMicrometer);
            SetAccent(m_TriggerRenderers, m_Gesture == Gesture.PullTrigger);

            m_Ray.enabled = ray;
            if (ray)
            {
                m_Ray.SetPosition(0, pose.position + rayDir * 0.06f);
                m_Ray.SetPosition(1, SkyOverlay.At(head, rayDir));
                m_Ray.widthMultiplier = 0.0015f;
                SkyOverlay.SetFade(m_Ray, GhostColor, 0.45f * fade, 0f);
            }
        }

        // Grip closed through the act, opening near its end.
        static float Closed(float t) => DemoKit.Smooth((t - 0.3f) / 0.08f) * (1f - DemoKit.Smooth((t - 0.86f) / 0.06f));

        void SetAccent(Renderer[] renderers, bool on)
        {
            foreach (var r in renderers)
            {
                var mats = r.sharedMaterials;
                var m = on ? m_Accent : m_Body;
                if (mats.Length > 0 && mats[0] == m) continue;
                for (int i = 0; i < mats.Length; i++) mats[i] = m;
                r.sharedMaterials = mats;
            }
        }

        static Pose Lerp(Pose a, Pose b, float k) => new Pose(Vector3.Lerp(a.position, b.position, k), Quaternion.Slerp(a.rotation, b.rotation, k));
    }
}
