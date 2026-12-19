using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Landfall.Common;
using Landfall.Core;
using UnityEngine;

namespace Landfall.Play
{
    /// <summary>
    /// The voyage: a state machine over the eight beats. Each beat poses the world (place, time,
    /// DR, chronometer error, which objects are on the table), lets the player find the thing out by handling an
    /// object, notices from real events that they have, and hands over to the next beat after a short pause and a
    /// fade. No words: the object the beat needs breathes with a soft light and sounds now and then
    /// (<see cref="WakeCue"/>) until it is taken up; objects not yet needed are stowed.
    /// <list type="number">
    /// <item>Stars have addresses: two different navigational stars or planets lit (pointing at the sky or touching
    /// dots on the globe). Cue: the globe. Night.</item>
    /// <item>The sky turns: time turned through an hour or more by the sky grab or the chronometer wheel (real-time
    /// running does not count). Cue: the chronometer.</item>
    /// <item>Move yourself: the pin rolled 5° or more of latitude. Cue: the pin on top of the globe.</item>
    /// <item>Measure: a Polaris sight whose circle passes within 3 nautical miles of the pin. Cue: the sextant (its
    /// cradle on the table while no sextant is in the scene).
    /// Evening star twilight from here on.</item>
    /// <item>Fix: three different bodies and a fix within 5 nautical miles of the truth. Cue: the sextant.</item>
    /// <item>Time is longitude: the chronometer error moved until the fix has shifted 2 nautical miles, then brought
    /// back to within half a mile. The kept sights are re-worked with the new error as it changes. Cue: the error knob.</item>
    /// <item>Sun: a Sun sight within 10 minutes of meridian passage whose meridian latitude is within 10 miles of the
    /// truth. Starts 12 minutes before local noon. Cue: the sextant.</item>
    /// <item>Lost: a random open-ocean place and date at star twilight, DR 30 to 120 miles off, globe stowed. Striking
    /// the bell with a fix scores it in nautical miles and brings the globe back; striking it again draws a new place.
    /// Cue: the sextant, then the bell once there is a fix.</item>
    /// </list>
    /// <para>Always (also when idle): binds the navigator to the scene's <see cref="ISextant"/> (found by a scene lookup,
    /// so this works before and after the sextant lands) and shows the ghost circle while the sextant is held with a body
    /// in its mirror.</para>
    /// <para>Runs by default from saved progress (<c>PlayerPrefs</c>). Stays idle, touching nothing, in tool sessions:
    /// when any debug key is set at start or a PlayMode test runner is present. Debug key <c>beat=&lt;n&gt;</c> starts
    /// beat n at once (at start or at any time) and turns progress saving off for the session.</para>
    /// <para>Hooks for the later ghost-hand and slip demonstrations: <see cref="BeatStarted"/>, <see cref="BeatCompleted"/>,
    /// <see cref="Cue"/>.</para>
    /// </summary>
    public sealed class Voyage : MonoBehaviour
    {
        public const string KeyBeat = "beat";
        public const int BeatCount = 8;
        public const string PrefUnlocked = "landfall.voyage.unlocked", PrefBeat = "landfall.voyage.beat";

        // Completion conditions.
        public const int StarsToName = 2;
        public const double TurnHours = 1.0;
        public const double MoveLatDeg = 5.0;
        public const double PolarisPassNm = 3.0;
        public const int FixBodies = 3;
        public const double FixNearNm = 5.0;
        public const double TimeShiftNm = 2.0, TimeBackNm = 0.5;
        public const double NoonWindowMin = 10.0, NoonLatNm = 10.0, NoonLeadMin = 12.0;

        const float HoldSeconds = 2.5f, FadeOutSeconds = 0.6f, FadeInSeconds = 0.9f;
        const string TestRunnerObject = "Code-based tests runner";

        /// <summary>The sextant cradle on the table (P2.1), BoatRoot space, a little above the top.</summary>
        static readonly Vector3 SextantCradle = new Vector3(0.40f, DeskLayout.TableTopY + 0.03f, 0.46f);

        public static Voyage Instance { get; private set; }

        /// <summary>The beat being played, 1..8, or 0 when idle.</summary>
        public int Beat { get; private set; }
        public int Unlocked { get; private set; } = 1;
        public bool IsTransitioning { get; private set; }
        /// <summary>Beat 8's last score, nautical miles from the truth (NaN before one).</summary>
        public double LastScoreNm { get; private set; } = double.NaN;
        public ISextant Sextant { get; private set; }
        public WakeCue Cue { get; private set; }
        public BeatSelector Selector { get; private set; }
        public CommitBell Bell { get; private set; }
        /// <summary>Touching a slip line shows its cause in the world.</summary>
        public CorrectionDemos Demos { get; private set; }
        /// <summary>The ghost controller that shows a beat's gesture after a long idle.</summary>
        public GhostCue Ghost { get; private set; }

        public event Action<int> BeatStarted;
        public event Action<int> BeatCompleted;

        PlayRoot m_Play;
        World m_World;
        DeskRoot m_Desk;
        Navigator m_Nav;
        MonoBehaviour m_SextantBehaviour;
        float m_NextSextantLook;
        bool m_Saving, m_Ready, m_Engaged, m_Ghost, m_Reworking, m_Scored, m_BellCued;
        Material m_VeilMaterial;
        MeshRenderer m_Veil;
        readonly System.Random m_Random = new System.Random();

        // Progress inside the current beat.
        readonly HashSet<SkyTarget> m_Named = new HashSet<SkyTarget>();
        readonly List<SightMark> m_BaseMarks = new List<SightMark>();
        double m_LastUt, m_TurnedDays, m_Lat0;
        double m_Err0, m_ErrApplied, m_BaseFixLat, m_BaseFixLon, m_MaxShiftNm;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Instance = null;

        public static Voyage Install(PlayRoot root)
        {
            var go = new GameObject("Voyage");
            go.transform.SetParent(root.transform, false);
            var v = go.AddComponent<Voyage>();
            Instance = v;
            v.m_Play = root;
            v.m_World = World.Instance;
            v.m_Desk = root.Desk;
            v.m_Nav = root.Desk.Navigator;
            v.Cue = WakeCue.Create(go.transform, root.Rig);
            v.Selector = BeatSelector.Install(v.m_World.BoatRoot, root.Rig);
            v.Selector.Chosen += v.Jump;
            v.Bell = CommitBell.Install(v.m_World.BoatRoot, root.Rig);
            v.Bell.Struck += v.OnBellStruck;
            v.Bell.gameObject.SetActive(false);
            v.BuildVeil(root.Rig);
            v.Demos = CorrectionDemos.Install(root, go.transform);
            v.Ghost = GhostCue.Install(v, root, go.transform);

            v.m_World.HighlightChanged += v.OnHighlight;
            v.m_World.PositionChanged += v.OnPosition;
            v.m_World.TimeJumped += v.OnTimeJumped;
            v.m_Nav.SightsChanged += v.OnSights;
            v.m_Nav.FixChanged += v.OnFix;
            DebugHooks.Changed += v.OnHook;
            return v;
        }

        void Start()
        {
            Unlocked = Mathf.Clamp(PlayerPrefs.GetInt(PrefUnlocked, 1), 1, BeatCount);
            Selector.SetState(1, Unlocked);
            if (TryBeatKey(DebugHooks.Get(KeyBeat), out int n)) Begin(n, fromDebug: true);
            else if (!ToolSession()) Begin(Mathf.Clamp(PlayerPrefs.GetInt(PrefBeat, 1), 1, Unlocked), fromDebug: false);
        }

        void OnDestroy()
        {
            DebugHooks.Changed -= OnHook;
            if (m_World != null)
            {
                m_World.HighlightChanged -= OnHighlight;
                m_World.PositionChanged -= OnPosition;
                m_World.TimeJumped -= OnTimeJumped;
            }
            if (m_Nav != null)
            {
                m_Nav.SightsChanged -= OnSights;
                m_Nav.FixChanged -= OnFix;
            }
            if (m_VeilMaterial != null) Destroy(m_VeilMaterial);
            if (Instance == this) Instance = null;
        }

        static bool ToolSession() => DebugHooks.All.Count > 0 || GameObject.Find(TestRunnerObject) != null;

        static bool TryBeatKey(string value, out int beat)
        {
            beat = 0;
            return value != null && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out beat)
                   && beat >= 1 && beat <= BeatCount;
        }

        void OnHook(string key, string value)
        {
            if (this == null) { DebugHooks.Changed -= OnHook; return; }
            if (string.Equals(key, KeyBeat, StringComparison.OrdinalIgnoreCase) && TryBeatKey(value, out int n)) Begin(n, fromDebug: true);
        }

        // ---------------------------------------------------------------- flow

        /// <summary>Starts a beat at once, without the pause and fade.</summary>
        void Begin(int beat, bool fromDebug)
        {
            m_Saving = !fromDebug && (Beat == 0 || m_Saving);
            StopAllCoroutines();
            IsTransitioning = false;
            SetVeil(0f);
            Unlocked = Math.Max(Unlocked, beat);
            Enter(beat, continuing: false);
        }

        /// <summary>The selector's choice: an unlocked beat, after a quick fade.</summary>
        void Jump(int beat)
        {
            if (Beat == 0) { Begin(beat, fromDebug: ToolSession()); return; }
            if (beat < 1 || beat > Unlocked || IsTransitioning) return;
            StartCoroutine(Transition(beat, continuing: false, quick: true));
        }

        bool Live(int beat) => m_Ready && !IsTransitioning && Beat == beat;

        void Complete()
        {
            if (!m_Ready || IsTransitioning) return;
            int done = Beat;
            m_Ready = false;
            Cue.Hide();
            BeatCompleted?.Invoke(done);
            if (done >= BeatCount) return;
            Unlocked = Math.Max(Unlocked, done + 1);
            SaveProgress();
            Selector.SetState(done, Unlocked);
            StartCoroutine(Transition(done + 1, continuing: true, quick: false));
        }

        IEnumerator Transition(int beat, bool continuing, bool quick)
        {
            IsTransitioning = true;
            m_Ready = false;
            Cue.Hide();
            if (!quick) yield return new WaitForSeconds(HoldSeconds);
            for (float t = 0f; t < FadeOutSeconds; t += Time.deltaTime) { SetVeil(t / FadeOutSeconds); yield return null; }
            SetVeil(1f);
            Enter(beat, continuing);
            for (float t = 0f; t < FadeInSeconds; t += Time.deltaTime) { SetVeil(1f - t / FadeInSeconds); yield return null; }
            SetVeil(0f);
            IsTransitioning = false;
        }

        /// <summary>Poses the world for a beat, stows and wakes the objects and puts the cue on the one it needs.
        /// Beat 6 straight after beat 5 keeps the player's sights and time.</summary>
        void Enter(int beat, bool continuing)
        {
            m_Ready = false;
            Beat = beat;
            var w = m_World;
            bool keep = beat == 6 && continuing && m_Nav.HasFix;
            if (!keep)
            {
                DateTime clock = DebugHooks.UtcOverride ?? DateTime.UtcNow;
                double lat = VoyagePlaces.HomeLatDeg, lon = VoyagePlaces.HomeLonDeg, drLat = lat, drLon = lon;
                double noon = VoyagePlaces.LocalNoonUt(clock, lon);
                DateTime utc;
                switch (beat)
                {
                    case 1: case 2: case 3:
                        utc = UtTime.ToDateTime(VoyagePlaces.LocalMidnightUt(noon, lon));
                        break;
                    case 4:
                        utc = VoyagePlaces.EveningStarTime(clock, lat, lon);
                        break;
                    case 5: case 6:
                        utc = VoyagePlaces.EveningStarTime(clock, lat, lon);
                        drLat = lat + SlipDemo.DrOffsetLatArcmin / 60.0;
                        drLon = lon + SlipDemo.DrOffsetLonArcmin / 60.0;
                        break;
                    case 7:
                        utc = UtTime.ToDateTime(noon - NoonLeadMin / 1440.0);
                        drLat = lat + SlipDemo.DrOffsetLatArcmin / 60.0;
                        drLon = lon + SlipDemo.DrOffsetLonArcmin / 60.0;
                        break;
                    default:
                        VoyagePlaces.DrawLost(m_Random, clock, out lat, out lon, out utc, out drLat, out drLon);
                        break;
                }
                w.TimeScale = 1.0;
                w.ChronometerErrorSec = 0.0;
                w.Highlight = SkyTarget.None;
                m_Nav.Clear();
                w.SetPosition(lat, lon);
                w.SetTime(utc);
                w.DrLatitudeDeg = drLat;
                w.DrLongitudeDeg = Angles.Norm180(drLon);
                if (beat == 6) m_Nav.AddDemoSights();
            }
            m_Desk.ClearGhost();
            m_Ghost = false;
            m_Scored = false;
            m_BellCued = false;
            Bell.ShowScore("");

            m_Named.Clear();
            m_LastUt = w.UtDays;
            m_TurnedDays = 0.0;
            m_Lat0 = w.LatitudeDeg;
            if (beat == 6) CaptureBase();

            Stow(beat);
            m_Engaged = false;
            Wake(beat);
            Selector.SetState(beat, Unlocked);
            SaveProgress();
            m_Ready = true;
            BeatStarted?.Invoke(beat);
        }

        void SaveProgress()
        {
            if (!m_Saving) return;
            PlayerPrefs.SetInt(PrefUnlocked, Unlocked);
            PlayerPrefs.SetInt(PrefBeat, Beat);
            PlayerPrefs.Save();
        }

        // ---------------------------------------------------------------- objects: stowed, awake, cued

        void Stow(int beat)
        {
            SetAwake(m_Desk.Globe.gameObject, beat != 8);
            SetAwake(m_Play.Instruments.Chronometer != null ? m_Play.Instruments.Chronometer.gameObject : null, beat >= 2);
            SetAwake(m_Desk.Slips.gameObject, beat >= 4);
            SetAwake(m_Desk.Sheet.gameObject, beat >= 5);
            SetAwake(SextantObject(), beat >= 4);
            SetAwake(Bell.gameObject, beat == 8);
        }

        static void SetAwake(GameObject go, bool awake)
        {
            if (go != null && go.activeSelf != awake) go.SetActive(awake);
        }

        // The sextant's own object, unless the ISextant lives on a root that holds other things.
        GameObject SextantObject()
        {
            if (m_SextantBehaviour == null) return null;
            var go = m_SextantBehaviour.gameObject;
            if (go.GetComponent<PlayRoot>() || go.GetComponent<InstrumentsRoot>() || go.GetComponent<DeskRoot>() || go.transform == m_World.BoatRoot) return null;
            return go;
        }

        void Wake(int beat)
        {
            var chrono = m_Play.Instruments.Chronometer;
            switch (beat)
            {
                case 1: Cue.Show(m_Desk.Globe.transform, Vector3.zero, 0.2f); break;
                case 2: if (chrono != null) Cue.Show(chrono.transform, new Vector3(0f, 0.07f, 0f), 0.13f); break;
                case 3: Cue.Show(m_Desk.Globe.transform, Vector3.up * (Globe.Radius + 0.015f), 0.06f); break;
                case 6: if (chrono != null) Cue.Show(chrono.Knob.transform, Vector3.zero, 0.05f); break;
                default: CueSextant(); break;
            }
        }

        void CueSextant()
        {
            var go = m_SextantBehaviour != null ? m_SextantBehaviour.gameObject : null;
            if (go == null) { Cue.Show(m_World.BoatRoot, SextantCradle, 0.12f); return; }   // no sextant in the scene yet: its place
            // Drawn meshes only: the hidden world-space lines of sight would pull the centre to the world origin.
            var renderers = go.GetComponentsInChildren<Renderer>().Where(r => r.enabled && !(r is LineRenderer)).ToArray();
            if (renderers.Length == 0) { Cue.Show(go.transform, Vector3.zero, 0.12f); return; }
            Bounds b = renderers[0].bounds;
            foreach (var r in renderers) b.Encapsulate(r.bounds);
            Cue.Show(go.transform, go.transform.InverseTransformPoint(b.center), Mathf.Clamp(b.extents.magnitude, 0.08f, 0.2f));
        }

        void Engage()
        {
            if (m_Engaged) return;
            m_Engaged = true;
            Cue.Hide();
        }

        static bool IsSextantBeat(int beat) => beat == 4 || beat == 5 || beat == 7 || beat == 8;

        // ---------------------------------------------------------------- the veil between beats

        void BuildVeil(Rig rig)
        {
            if (rig == null || rig.HeadCamera == null) return;
            m_VeilMaterial = WakeCue.OverlayMaterial("Voyage veil", null, 4000);
            m_Veil = WakeCue.CreateQuad(rig.HeadCamera.transform, m_VeilMaterial);
            m_Veil.gameObject.name = "Voyage veil";
            m_Veil.transform.SetLocalPositionAndRotation(new Vector3(0f, 0f, 0.08f), Quaternion.identity);
            m_Veil.transform.localScale = Vector3.one * 0.6f;
        }

        void SetVeil(float alpha)
        {
            if (m_Veil == null) return;
            m_Veil.enabled = alpha > 0f;
            m_VeilMaterial.color = new Color(0f, 0f, 0f, Mathf.Clamp01(alpha));
        }

        // ---------------------------------------------------------------- per frame

        void Update()
        {
            var w = m_World;
            if (w == null) return;

            if (m_SextantBehaviour == null && Time.unscaledTime >= m_NextSextantLook) FindSextant();
            var sx = m_SextantBehaviour != null ? Sextant : null;

            // Ghost circle: sextant held with a body in the index mirror's line of sight.
            if (sx != null && sx.Held && sx.Target != SkyTarget.None)
            {
                m_Desk.SetGhost(sx.Target, sx.ReadingDeg);
                m_Ghost = true;
            }
            else if (m_Ghost)
            {
                m_Desk.ClearGhost();
                m_Ghost = false;
            }

            // Beat 2: time turned by hand (scrubs), net of the clock running.
            double turned = w.UtDays - m_LastUt - Time.deltaTime * w.TimeScale / 86400.0;
            m_LastUt = w.UtDays;

            if (!m_Ready || IsTransitioning) return;
            if (IsSextantBeat(Beat) && sx != null && sx.Held) Engage();
            switch (Beat)
            {
                case 2:
                    m_TurnedDays += Math.Abs(turned);
                    if (m_TurnedDays > 60.0 / 86400.0) Engage();
                    if (m_TurnedDays * 24.0 >= TurnHours) Complete();
                    break;
                case 6:
                    UpdateTimeIsLongitude();
                    break;
                case 8:
                    if (m_Nav.HasFix && !m_BellCued && !m_Scored)
                    {
                        m_BellCued = true;
                        Cue.Show(Bell.transform, new Vector3(0f, 0.03f, 0f), 0.06f);
                    }
                    break;
            }
        }

        void FindSextant()
        {
            m_NextSextantLook = Time.unscaledTime + 0.5f;
            Sextant = null;
            foreach (var b in FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (b is ISextant s) { m_SextantBehaviour = b; Sextant = s; break; }
            }
            if (Sextant == null) return;
            if (!m_Nav.IsBound) m_Nav.Bind(Sextant);
            if (Beat == 0) return;
            SetAwake(SextantObject(), Beat >= 4);
            if (IsSextantBeat(Beat) && m_Ready && !m_Engaged && !m_BellCued) CueSextant();
        }

        // ---------------------------------------------------------------- completion from events

        void OnTimeJumped() => m_LastUt = m_World.UtDays;

        void OnHighlight()
        {
            if (!Live(1)) return;
            Engage();
            var t = m_World.Highlight;
            if (t.IsNavigational && m_Named.Add(t) && m_Named.Count >= StarsToName) Complete();
        }

        void OnPosition()
        {
            if (!Live(3)) return;
            Engage();
            if (Math.Abs(m_World.LatitudeDeg - m_Lat0) >= MoveLatDeg) Complete();
        }

        void OnSights()
        {
            if (m_Reworking || m_Nav.Sights.Count == 0) return;
            if (Live(4)) CheckPolaris();
            else if (Live(5)) CheckFix();
            else if (Live(7)) CheckNoon();
        }

        void OnFix()
        {
            if (!m_Reworking && Live(5)) CheckFix();
        }

        // Beat 4: the Polaris circle passes through the pin (the intercept at the true position is the distance).
        void CheckPolaris()
        {
            var s = m_Nav.Sights[m_Nav.Sights.Count - 1];
            if (!s.Reduced || s.Mark.Target.NavStarIndex != 0) return;
            var lop = PositionFix.ComputeLop(s.Sight, m_World.LatitudeDeg, m_World.LongitudeDeg);
            if (Math.Abs(lop.InterceptNm) <= PolarisPassNm) Complete();
        }

        // Beat 5: three different bodies cross near the pin.
        void CheckFix()
        {
            if (!m_Nav.HasFix) return;
            var bodies = new HashSet<SkyTarget>();
            foreach (var s in m_Nav.Sights) if (s.Reduced) bodies.Add(s.Mark.Target);
            if (bodies.Count < FixBodies) return;
            var f = m_Nav.Fix;
            if (VoyagePlaces.DistanceNm(f.LatDeg, f.LonDeg, m_World.LatitudeDeg, m_World.LongitudeDeg) <= FixNearNm) Complete();
        }

        // Beat 6: re-work the kept sights with the chronometer error as it is now; out by miles, then back.
        void CaptureBase()
        {
            m_BaseMarks.Clear();
            foreach (var s in m_Nav.Sights) if (s.Reduced) m_BaseMarks.Add(s.Mark);
            m_Err0 = m_ErrApplied = m_World.ChronometerErrorSec;
            m_MaxShiftNm = 0.0;
            if (m_Nav.HasFix) { m_BaseFixLat = m_Nav.Fix.LatDeg; m_BaseFixLon = m_Nav.Fix.LonDeg; }
            else { m_BaseFixLat = m_World.LatitudeDeg; m_BaseFixLon = m_World.LongitudeDeg; }
        }

        void UpdateTimeIsLongitude()
        {
            double err = m_World.ChronometerErrorSec;
            if (err != m_ErrApplied)
            {
                Engage();
                m_ErrApplied = err;
                m_Reworking = true;
                m_Nav.Clear();
                foreach (var m in m_BaseMarks)
                    m_Nav.AddSight(new SightMark(m.Target, m.HsDeg, m.ChronometerTime.AddSeconds(err - m_Err0), m.HeightOfEyeM, m.Limb));
                m_Reworking = false;
            }
            if (!m_Nav.HasFix) return;
            double shift = VoyagePlaces.DistanceNm(m_Nav.Fix.LatDeg, m_Nav.Fix.LonDeg, m_BaseFixLat, m_BaseFixLon);
            m_MaxShiftNm = Math.Max(m_MaxShiftNm, shift);
            if (m_MaxShiftNm >= TimeShiftNm && shift <= TimeBackNm) Complete();
        }

        // Beat 7: a Sun sight at meridian passage; its meridian latitude is the pin's.
        void CheckNoon()
        {
            var s = m_Nav.Sights[m_Nav.Sights.Count - 1];
            if (!s.Reduced || s.Mark.Target != SkyTarget.Body(NavBody.Sun)) return;
            double transit = MeridianPassage.TransitUt(NavBody.Sun, s.Ut, m_World.LongitudeDeg);
            if (Math.Abs(s.Ut - transit) * 1440.0 > NoonWindowMin) return;
            bool bearsSouth = s.Lop.ZnDeg > 90.0 && s.Lop.ZnDeg < 270.0;
            double lat = MeridianPassage.LatitudeFromMeridianAltitude(s.Breakdown.Ho, s.DecDeg, bearsSouth);
            if (Math.Abs(lat - m_World.LatitudeDeg) * 60.0 <= NoonLatNm) Complete();
        }

        // Beat 8: the bell commits the fix (and, once scored, draws a new place).
        void OnBellStruck()
        {
            if (Beat != BeatCount || IsTransitioning) return;
            if (m_Scored) { StartCoroutine(Transition(BeatCount, continuing: false, quick: true)); return; }
            if (!m_Ready || !m_Nav.HasFix) return;
            var f = m_Nav.Fix;
            LastScoreNm = VoyagePlaces.DistanceNm(f.LatDeg, f.LonDeg, m_World.LatitudeDeg, m_World.LongitudeDeg);
            Bell.ShowScore(LastScoreNm.ToString("0.0", CultureInfo.InvariantCulture) + " nm");
            m_Scored = true;
            SetAwake(m_Desk.Globe.gameObject, true);   // the truth: the pin on the globe
            Complete();
        }
    }
}
