using System;
using System.Collections.Generic;
using System.Globalization;
using Landfall.Common;
using Landfall.Core;
using UnityEngine;

namespace Landfall.Play
{
    /// <summary>
    /// Touching (holding) a line of a sight slip shows the cause of that correction in the world; letting go puts
    /// everything back. Every number comes from Core through the navigator and World; nothing here is navigation
    /// arithmetic, only placing marks where Core's angles say.
    /// <list type="bullet">
    /// <item>Dip: a plumb line from eye height down to the sea and a sight line dipping to the horizon beside the player;
    /// above the slip a magnified window on the horizon with an eye-level line across it, so the gap is the dip. The
    /// slip is re-worked live for the current height of eye as the player crouches or stands.</item>
    /// <item>R: the air is taken away (<see cref="World.RefractionScale"/> eased to 0 and back); faint rings stay where
    /// the sight's body and every low body appeared, with a thread down to where each now is.</item>
    /// <item>IC: the sextant set to zero looking at the horizon, shown in a window above it (or, at the eye, the
    /// reading itself set to zero for the hold): the step between the direct and reflected horizons is the error.</item>
    /// <item>SD: the body's disc magnified above the slip, with its centre and the observed limb marked.</item>
    /// <item>PA: on the globe, lines from the centre of the Earth and from the pin to the body at its true distance
    /// (globe radii from the horizontal parallax); the angle where they meet is the parallax.</item>
    /// <item>Ho, Hc, intercept: the sight's circle stands out on the globe (others dim; Hc adds the circle through the
    /// DR), the sheet eases to a scale where the line of position shows and it is inked over; for the intercept the gap
    /// from the DR to the line pulses.</item>
    /// </list>
    /// <para>Debug keys: <c>demo=&lt;slip&gt;/&lt;SlipRowKind&gt;</c> holds a line as if touched;
    /// <c>demo.ie=&lt;arcmin&gt;</c> sets the sextant's index error (and re-marks <c>sights=demo</c>);
    /// <c>demo.moon=1</c> adds a perfect lower-limb Moon sight at the true position now.</para>
    /// </summary>
    public sealed class CorrectionDemos : MonoBehaviour
    {
        public const string KeyHold = "demo", KeyIndexError = "demo.ie", KeyMoon = "demo.moon";

        /// <summary>Seconds to take the air away or give it back.</summary>
        public const float AirSeconds = 1.5f;
        /// <summary>Bodies below this apparent altitude get a "where it appeared" ring when the air goes, degrees.</summary>
        public const double LowAltitudeDeg = 10.0;

        const float InsetDiameter = 0.11f, InsetLift = 0.15f, SheetSeconds = 0.8f;
        const float HorizonFieldDeg = 0.3f;
        const int MaxSkyMarks = 8, RingPoints = 32;
        static readonly Color Chalk = new Color(0.92f, 0.95f, 1f);
        static readonly Color Amber = new Color(1f, 0.78f, 0.45f);

        /// <summary>The slip whose line is held, or -1.</summary>
        public int Slip { get; private set; } = -1;
        /// <summary>The line held, or null.</summary>
        public SlipRowKind? Row { get; private set; }

        World m_World;
        DeskRoot m_Desk;
        PlayRoot m_Play;
        Rig m_Rig;
        SightSlips Slips => m_Desk.Slips;
        Navigator Nav => m_Desk.Navigator;

        // No air.
        float m_Air = 1f;
        bool m_OwnAir;
        double m_AirBase = 1.0;
        readonly List<SkyTarget> m_Marked = new List<SkyTarget>();
        readonly List<Vector3> m_Appeared = new List<Vector3>();
        readonly List<float> m_RingDeg = new List<float>();

        // Pieces.
        ScopeInset m_Inset;
        Material m_Line, m_Through, m_Warm, m_Ink;
        LineRenderer m_Plumb, m_SightLine, m_Geo, m_Topo, m_MoonRing, m_Lop, m_Gap;
        readonly LineRenderer[] m_Rings = new LineRenderer[MaxSkyMarks], m_Drops = new LineRenderer[MaxSkyMarks];

        double m_LiveEye = double.NaN;
        bool m_Zeroed;
        double m_SavedReading;
        bool m_GlobeFocused;

        // Sheet: zoom and centre eased to the held sight and back.
        float m_SheetT, m_Zoom0, m_Zoom1;
        double m_Lat0, m_Lon0, m_Lat1, m_Lon1;
        bool m_SheetSaved;

        public static CorrectionDemos Install(PlayRoot play, Transform parent)
        {
            var go = new GameObject("Correction demos");
            go.transform.SetParent(parent, false);
            var d = go.AddComponent<CorrectionDemos>();
            d.m_Play = play;
            d.m_Desk = play.Desk;
            d.m_Rig = play.Rig;
            d.m_World = World.Instance;
            d.Build();
            d.Slips.RowHeld += d.OnRowHeld;
            d.Nav.SightsChanged += d.OnSights;
            DebugHooks.Changed += d.OnHook;
            return d;
        }

        void Build()
        {
            m_Line = DemoKit.Material("Demo line", Chalk);
            m_Through = DemoKit.Material("Demo plumb", Chalk, throughSolids: true);
            m_Warm = DemoKit.Material("Demo warm", Amber);
            m_Ink = DemoKit.Material("Demo ink", Color.white, queue: 3055);
            var t = transform;
            m_Inset = new ScopeInset(t);
            m_Plumb = DemoKit.Line(t, "Plumb line", m_Through, 0.0015f);
            m_SightLine = DemoKit.Line(t, "Sight line", m_Line, 0.0015f);
            m_Geo = DemoKit.Line(t, "From the centre", m_Line, 0.0012f);
            m_Topo = DemoKit.Line(t, "From the pin", m_Warm, 0.0012f);
            m_MoonRing = DemoKit.Line(t, "Body at its distance", m_Line, 0.0015f, RingPoints, loop: true);
            m_Lop = DemoKit.Line(t, "Line of position", m_Ink, 0.0014f);
            m_Gap = DemoKit.Line(t, "Intercept", m_Ink, 0.0022f);
            for (int i = 0; i < MaxSkyMarks; i++)
            {
                m_Rings[i] = DemoKit.Line(t, "Appeared " + i, m_Line, 1f, RingPoints, loop: true);
                m_Drops[i] = DemoKit.Line(t, "Dropped " + i, m_Line, 1f);
            }
        }

        void Start() => ApplyKeys(null);

        void OnDestroy()
        {
            DebugHooks.Changed -= OnHook;
            if (m_Desk != null) { Slips.RowHeld -= OnRowHeld; Nav.SightsChanged -= OnSights; }
            if (m_OwnAir && m_World != null) m_World.RefractionScale = m_AirBase;
            m_Inset?.Destroy();
            foreach (var m in new[] { m_Line, m_Through, m_Warm, m_Ink }) if (m != null) Destroy(m);
        }

        // ---------------------------------------------------------------- hold and release

        void OnRowHeld(int slip, SlipRowKind row, bool down)
        {
            if (down) Hold(slip, row);
            else if (slip == Slip && Row == row) Release();
        }

        void OnSights()
        {
            if (Slip >= Nav.Sights.Count) Release();
        }

        /// <summary>Starts the demonstration of one line of one slip (what touching it does).</summary>
        public void Hold(int slip, SlipRowKind row)
        {
            if (Row.HasValue) Release();
            if (m_World == null || slip < 0 || slip >= Nav.Sights.Count) return;
            Slip = slip;
            Row = row;
            Slips.SetActiveRow(slip, row);
            var s = Nav.Sights[slip];
            switch (row)
            {
                case SlipRowKind.Refraction:
                    if (!m_OwnAir) { m_OwnAir = true; m_AirBase = m_World.RefractionScale; }
                    if (m_Air >= 1f) CaptureAppeared(s.Mark.Target);
                    break;
                case SlipRowKind.IndexError:
                    var sx = Sextant;
                    if (sx != null && sx.AtEye) { m_Zeroed = true; m_SavedReading = sx.ReadingDeg; sx.SetReading(0.0); }
                    break;
                case SlipRowKind.Ho: case SlipRowKind.Hc: case SlipRowKind.Intercept:
                    if (s.Reduced) { FocusGlobe(slip, row == SlipRowKind.Hc); AimSheet(s); }
                    break;
            }
        }

        /// <summary>Ends the demonstration and puts everything back (the air and the sheet ease back).</summary>
        public void Release()
        {
            if (!Row.HasValue) return;
            int slip = Slip;
            var row = Row.Value;
            Slip = -1;
            Row = null;
            if (slip < Nav.Sights.Count)
            {
                Slips.SetActiveRow(slip, null);
                if (row == SlipRowKind.Dip) Slips.SetContent(slip, DeskRoot.SlipContentOf(Nav.Sights[slip], DeskPalette.Ink(slip)));
            }
            m_LiveEye = double.NaN;
            if (m_Zeroed) { m_Zeroed = false; Sextant?.SetReading(m_SavedReading); }
            if (m_GlobeFocused) { m_GlobeFocused = false; SetGlobeCircles(-1, false); }
            m_Inset.Hide(Sextant != null && Sextant.AtEye);
            foreach (var l in new[] { m_Plumb, m_SightLine, m_Geo, m_Topo, m_MoonRing, m_Lop, m_Gap }) l.enabled = false;
        }

        SextantDevice Sextant => m_Play != null && m_Play.Instruments != null ? m_Play.Instruments.Sextant as SextantDevice : null;

        // ---------------------------------------------------------------- per frame

        void LateUpdate()
        {
            if (m_World == null || m_Rig == null) return;
            UpdateAir();
            UpdateSheet();
            if (!Row.HasValue) return;
            if (!Slips.isActiveAndEnabled || Slip >= Nav.Sights.Count) { Release(); return; }
            var s = Nav.Sights[Slip];
            switch (Row.Value)
            {
                case SlipRowKind.Dip: ShowDip(s); break;
                case SlipRowKind.IndexError: ShowIndexError(); break;
                case SlipRowKind.SemiDiameter: ShowSemiDiameter(s); break;
                case SlipRowKind.Parallax: ShowParallax(s); break;
                case SlipRowKind.Ho: case SlipRowKind.Hc: case SlipRowKind.Intercept:
                    if (s.Reduced) ShowLop(s, Row.Value == SlipRowKind.Intercept);
                    break;
            }
        }

        Vector3 Head => m_Rig.Head.position;
        Vector3 Forward => Vector3.ProjectOnPlane(m_World.BoatRoot.forward, Vector3.up).normalized;
        Vector3 Right => Vector3.Cross(Vector3.up, Forward);

        // Dip: plumb line and sight line beside the player, the horizon window above the slip, the slip worked live.
        void ShowDip(NavigatorSight s)
        {
            double eye = m_World.HeightOfEyeM;
            if (double.IsNaN(m_LiveEye) || Math.Abs(eye - m_LiveEye) > 0.002)
            {
                m_LiveEye = eye;
                var m = s.Mark;
                var live = Nav.Work(new SightMark(m.Target, m.HsDeg, m.ChronometerTime, eye, m.Limb));
                Slips.SetContent(Slip, DeskRoot.SlipContentOf(live, DeskPalette.Ink(Slip)));
            }

            var a = Head + Right * 0.55f + Forward * 1.0f;
            m_Plumb.enabled = true;
            m_Plumb.SetPosition(0, a);
            m_Plumb.SetPosition(1, a - Vector3.up * (float)eye);
            SkyOverlay.SetFade(m_Plumb, Chalk, 0.8f, 0.8f);
            float dipDeg = (float)(m_World.Frame.DipArcmin / 60.0);
            var toHorizon = Quaternion.AngleAxis(dipDeg, Right) * Forward;
            m_SightLine.enabled = true;
            m_SightLine.SetPosition(0, a);
            m_SightLine.SetPosition(1, a + toHorizon * SkyOverlay.Distance);
            SkyOverlay.SetFade(m_SightLine, Chalk, 0.8f, 0.15f);

            var centre = Slips.RowCentre(Slip, SlipRowKind.Dip) + Vector3.up * InsetLift + Forward * 0.04f;
            if (m_Inset.Show(centre, Head, InsetDiameter, HorizonFieldDeg, Quaternion.LookRotation(Forward, Vector3.up), 0.0, 0, 0, Head, SextantAtEye))
                m_Inset.Mark(0, new Vector2(-0.48f * HorizonFieldDeg, 0f), new Vector2(0.48f * HorizonFieldDeg, 0f), new Color(Chalk.r, Chalk.g, Chalk.b, 0.85f));
        }

        // IC: the sextant at zero on the horizon; the window shows the direct and reflected horizons apart by the error.
        void ShowIndexError()
        {
            var sx = Sextant;
            if (sx == null || sx.AtEye) { m_Inset.Hide(sx != null && sx.AtEye); return; }
            float dipDeg = (float)(m_World.Frame.DipArcmin / 60.0);
            var los = Quaternion.AngleAxis(dipDeg, Right) * Forward;
            double angle = Core.Sextant.AngleFromReading(0.0, m_World.SextantIndexErrorArcmin);
            var centre = sx.Body.transform.position + Vector3.up * (InsetLift + 0.02f);
            m_Inset.Show(centre, Head, InsetDiameter, HorizonFieldDeg, Quaternion.LookRotation(los, Vector3.up), angle, 0, 0, Head, false);
        }

        // SD: the disc magnified, its centre and the observed limb marked; the line between them is the correction.
        void ShowSemiDiameter(NavigatorSight s)
        {
            var t = s.Mark.Target;
            if (t.Kind != SkyTargetKind.Body) return;
            var dir = m_World.Direction(t);
            double sdDeg = s.Breakdown.SemiDiameterArcmin / 60.0;          // + lower limb (the limb is below the centre)
            float field = Mathf.Clamp((float)Math.Abs(sdDeg) * 4f, 0.4f, 1.2f);
            bool sun = t.AsBody == NavBody.Sun;
            var centre = Slips.RowCentre(Slip, SlipRowKind.SemiDiameter) + Vector3.up * InsetLift + Forward * 0.04f;
            var up = Vector3.ProjectOnPlane(Vector3.up, dir);
            if (!m_Inset.Show(centre, Head, InsetDiameter, field, Quaternion.LookRotation(dir, up), 0.0, sun ? 4 : 0, sun ? 3 : 0, Head, SextantAtEye)) return;
            float tick = field * 0.07f, limb = -(float)sdDeg;
            var c = new Color(Amber.r, Amber.g, Amber.b, 0.9f);
            m_Inset.Mark(0, new Vector2(-tick, 0f), new Vector2(tick, 0f), c);
            m_Inset.Mark(1, new Vector2(0f, -tick), new Vector2(0f, tick), c);
            m_Inset.Mark(2, new Vector2(-tick, limb), new Vector2(tick, limb), c);
            m_Inset.Mark(3, Vector2.zero, new Vector2(0f, limb), new Color(c.r, c.g, c.b, 0.5f), 0.6f);
        }

        // PA: centre of the Earth and the observer, each with a line to the body placed at its real distance in globe
        // radii (1 / sin HP); the lines meet at the body at the parallax angle.
        void ShowParallax(NavigatorSight s)
        {
            var t = s.Mark.Target;
            var globe = m_Desk.Globe;
            if (t.Kind != SkyTargetKind.Body || !globe.isActiveAndEnabled) return;
            var b = m_World.Frame.Bodies[t.Id];
            m_World.GeographicalPosition(t, out double gpLat, out double gpLon);
            if (!globe.TryGetSurfacePosition(m_World.LatitudeDeg, m_World.LongitudeDeg, out var pin)
                || !globe.TryGetSurfacePosition(gpLat, gpLon, out var gp)) return;
            var c = globe.Centre;
            float distance = Globe.Radius / Mathf.Sin((float)(b.HpArcmin / 60.0 * Mathf.Deg2Rad));
            var body = c + (gp - c).normalized * distance;
            m_Geo.enabled = m_Topo.enabled = m_MoonRing.enabled = true;
            m_Geo.SetPosition(0, c); m_Geo.SetPosition(1, body);
            m_Topo.SetPosition(0, pin); m_Topo.SetPosition(1, body);
            SkyOverlay.SetFade(m_Geo, Chalk, 0.85f, 0.5f);
            SkyOverlay.SetFade(m_Topo, Amber, 0.95f, 0.6f);
            float r = Globe.Radius * (float)(b.SdArcmin / b.HpArcmin);
            var face = Quaternion.LookRotation(body - Head);
            for (int i = 0; i < RingPoints; i++)
            {
                float a = i * 2f * Mathf.PI / RingPoints;
                m_MoonRing.SetPosition(i, body + face * new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * r);
            }
            SkyOverlay.SetFade(m_MoonRing, Chalk, 0.7f, 0.7f);
            m_MoonRing.widthMultiplier = 0.0015f * Mathf.Max(1f, Vector3.Distance(Head, body) / 2f);
        }

        // Ho / Hc / intercept on the sheet: the line of position inked over; the intercept pulses from the DR.
        void ShowLop(NavigatorSight s, bool intercept)
        {
            var sheet = m_Desk.Sheet;
            if (!sheet.isActiveAndEnabled) return;
            var lop = s.Lop;
            lop.EndPoints(DeskRoot.LopHalfLengthNm, out double a1, out double o1, out double a2, out double o2);
            var ink = DeskPalette.Ink(Slip);
            m_Lop.enabled = Paper(sheet, a1, o1, out var p1) & Paper(sheet, a2, o2, out var p2);
            if (m_Lop.enabled) { m_Lop.SetPosition(0, p1); m_Lop.SetPosition(1, p2); SkyOverlay.SetFade(m_Lop, ink, 0.95f, 0.95f); }
            bool gap = Paper(sheet, lop.ApLatDeg, lop.ApLonDeg, out var ap) & Paper(sheet, lop.FootLatDeg, lop.FootLonDeg, out var foot);
            m_Gap.enabled = intercept && gap;
            if (!m_Gap.enabled) return;
            m_Gap.SetPosition(0, ap);
            m_Gap.SetPosition(1, foot);
            float pulse = 0.25f + 0.75f * (0.5f + 0.5f * Mathf.Sin(Time.time * 2f * Mathf.PI * 0.7f));
            SkyOverlay.SetFade(m_Gap, ink, pulse, pulse);
        }

        static bool Paper(PlottingSheet sheet, double lat, double lon, out Vector3 world)
        {
            bool ok = sheet.LatLonToPaper(lat, lon, out double x, out double y);
            world = sheet.transform.TransformPoint(new Vector3((float)x, 0.0016f, (float)y));
            return ok;
        }

        bool SextantAtEye => Sextant != null && Sextant.AtEye;

        // ---------------------------------------------------------------- no air

        void CaptureAppeared(SkyTarget sight)
        {
            m_Marked.Clear();
            m_Appeared.Clear();
            m_RingDeg.Clear();
            var low = new List<(double alt, SkyTarget t)>();
            for (int b = 0; b < World.BodyCount; b++) Consider(SkyTarget.Body((NavBody)b));
            for (int k = 0; k < NavStars.Count; k++) Consider(SkyTarget.NavStar(k));
            low.Sort((p, q) => p.alt.CompareTo(q.alt));
            if (sight.IsNavigational && m_World.IsVisible(sight)) Add(sight);
            foreach (var (_, t) in low) if (m_Marked.Count < MaxSkyMarks && t != sight) Add(t);

            void Consider(SkyTarget t)
            {
                if (t == SkyTarget.None || !m_World.IsVisible(t)) return;
                double alt = m_World.AltAz(t).AltApparent;
                if (alt < LowAltitudeDeg) low.Add((alt, t));
            }

            void Add(SkyTarget t)
            {
                m_Marked.Add(t);
                m_Appeared.Add(m_World.Direction(t));
                bool disc = t.Kind == SkyTargetKind.Body && (t.AsBody == NavBody.Sun || t.AsBody == NavBody.Moon);
                m_RingDeg.Add(disc ? (float)(m_World.Frame.Bodies[t.Id].SdArcmin / 60.0) + 0.08f : 0.25f);
            }
        }

        void UpdateAir()
        {
            bool noAir = Row == SlipRowKind.Refraction;
            if (m_OwnAir)
            {
                m_Air = Mathf.MoveTowards(m_Air, noAir ? 0f : 1f, Time.deltaTime / AirSeconds);
                m_World.RefractionScale = m_AirBase * DemoKit.Smooth(m_Air);
                if (!noAir && m_Air >= 1f) { m_OwnAir = false; m_World.RefractionScale = m_AirBase; }
            }
            float alpha = 0.7f * (1f - DemoKit.Smooth(m_Air));
            for (int i = 0; i < MaxSkyMarks; i++)
            {
                bool on = m_OwnAir && i < m_Marked.Count && alpha > 0.005f;
                m_Rings[i].enabled = m_Drops[i].enabled = on;
                if (!on) continue;
                var head = Head;
                var was = m_Appeared[i];
                var c = SkyOverlay.At(head, was);
                float r = SkyOverlay.Size(m_RingDeg[i]);
                var face = Quaternion.LookRotation(was, Vector3.up);
                for (int k = 0; k < RingPoints; k++)
                {
                    float a = k * 2f * Mathf.PI / RingPoints;
                    m_Rings[i].SetPosition(k, c + face * new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * r);
                }
                m_Rings[i].widthMultiplier = SkyOverlay.Size(0.04f);
                SkyOverlay.SetFade(m_Rings[i], Chalk, alpha, alpha);
                var now = m_World.Direction(m_Marked[i]);
                m_Drops[i].SetPosition(0, c - (face * Vector3.up) * r);
                m_Drops[i].SetPosition(1, SkyOverlay.At(head, now));
                m_Drops[i].widthMultiplier = SkyOverlay.Size(0.03f);
                SkyOverlay.SetFade(m_Drops[i], Chalk, alpha * 0.8f, alpha * 0.3f);
            }
        }

        // ---------------------------------------------------------------- globe and sheet

        void FocusGlobe(int slip, bool withHc)
        {
            m_GlobeFocused = true;
            SetGlobeCircles(slip, withHc);
        }

        // The navigator's circles as DeskRoot draws them, the focused one at full strength and the rest dim.
        void SetGlobeCircles(int focus, bool withHc)
        {
            var circles = new List<GlobeCircle>();
            var sights = Nav.Sights;
            for (int i = 0; i < sights.Count; i++)
            {
                var s = sights[i];
                if (!s.Reduced) continue;
                float strength = focus < 0 || i == focus ? 1f : 0.15f;
                circles.Add(new GlobeCircle(s.Circle.GpLatDeg, s.Circle.GpLonDeg, s.Circle.RadiusDeg, DeskPalette.Ink(i), strength));
                if (i == focus && withHc)
                {
                    var hc = AltitudeCircle.FromSight(s.GhaDeg, s.DecDeg, s.Lop.HcDeg);
                    circles.Add(new GlobeCircle(hc.GpLatDeg, hc.GpLonDeg, hc.RadiusDeg, DeskPalette.Ink(i), 0.6f));
                }
            }
            m_Desk.Globe.SetCircles(circles);
        }

        // Eases the sheet to a scale where the intercept and line of position show, centred on the assumed position.
        void AimSheet(NavigatorSight s)
        {
            var sheet = m_Desk.Sheet;
            if (!m_SheetSaved) { m_SheetSaved = true; m_Zoom0 = sheet.Zoom; m_Lat0 = sheet.CentreLatDeg; m_Lon0 = sheet.CentreLonDeg; }
            double halfNm = Math.Max(PlottingSheet.FineHalfWidthNm, Math.Min(PlottingSheet.OceanHalfWidthNm, 2.5 * Math.Abs(s.Lop.InterceptNm) + 6.0));
            m_Zoom1 = (float)(Math.Log(halfNm / PlottingSheet.OceanHalfWidthNm) / Math.Log(PlottingSheet.FineHalfWidthNm / PlottingSheet.OceanHalfWidthNm));
            m_Lat1 = s.Lop.ApLatDeg;
            m_Lon1 = s.Lop.ApLonDeg;
        }

        void UpdateSheet()
        {
            if (!m_SheetSaved) return;
            bool on = Row == SlipRowKind.Ho || Row == SlipRowKind.Hc || Row == SlipRowKind.Intercept;
            m_SheetT = Mathf.MoveTowards(m_SheetT, on ? 1f : 0f, Time.deltaTime / SheetSeconds);
            float k = DemoKit.Smooth(m_SheetT);
            var sheet = m_Desk.Sheet;
            sheet.Zoom = Mathf.Lerp(m_Zoom0, m_Zoom1, k);
            sheet.SetView(m_Lat0 + (m_Lat1 - m_Lat0) * k, m_Lon0 + Angles.Norm180(m_Lon1 - m_Lon0) * k);
            if (!on && m_SheetT <= 0f) m_SheetSaved = false;
        }

        // ---------------------------------------------------------------- debug keys

        void OnHook(string key, string value)
        {
            if (this == null) { DebugHooks.Changed -= OnHook; return; }
            if (key != null && key.StartsWith(KeyHold, StringComparison.OrdinalIgnoreCase)) ApplyKeys(key);
        }

        void ApplyKeys(string changed)
        {
            if (m_World == null) return;
            bool all = changed == null;
            if ((all || Is(changed, KeyIndexError)) && DebugHooks.TryGet(KeyIndexError, out _))
            {
                m_World.SextantIndexErrorArcmin = DebugHooks.GetDouble(KeyIndexError, 0.0);
                if (string.Equals(DebugHooks.Get(Navigator.KeySights), "demo", StringComparison.OrdinalIgnoreCase)) Nav.AddDemoSights();
            }
            if ((all || Is(changed, KeyMoon)) && DebugHooks.GetBool(KeyMoon)) AddMoonSight();
            if (all || Is(changed, KeyHold))
            {
                if (TryParseHold(DebugHooks.Get(KeyHold), out int slip, out var row)) Hold(slip, row);
                else Release();
            }
        }

        static bool Is(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        static bool TryParseHold(string value, out int slip, out SlipRowKind row)
        {
            slip = -1; row = default;
            if (string.IsNullOrEmpty(value)) return false;
            int slash = value.IndexOf('/');
            return slash > 0
                   && int.TryParse(value.Substring(0, slash), NumberStyles.Integer, CultureInfo.InvariantCulture, out slip)
                   && Enum.TryParse(value.Substring(slash + 1), true, out row);
        }

        // A perfect lower-limb Moon sight now at the true position: Hs from Core's Hc there (Corrections.SimulateHs).
        void AddMoonSight()
        {
            var w = m_World;
            double ut = w.UtDays, eye = w.HeightOfEyeM;
            var a = Almanac.Body(NavBody.Moon, ut);
            SightReduction.HcZn(w.LatitudeDeg, a.Dec, SightReduction.Lha(a.Gha, w.LongitudeDeg), out double ho, out double zn);
            var instrument = SextantSight.Moon(0.0, w.SextantIndexErrorArcmin, eye, Limb.Lower, a.HpArcmin, w.LatitudeDeg, zn, w.TemperatureC, w.PressureHpa);
            double hs = Corrections.SimulateHs(instrument, ho);
            Nav.AddSight(new SightMark(SkyTarget.Body(NavBody.Moon), hs, w.ChronometerTime, eye, Limb.Lower));
        }
    }
}
