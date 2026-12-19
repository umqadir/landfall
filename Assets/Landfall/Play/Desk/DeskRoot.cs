using System;
using System.Collections.Generic;
using System.Reflection;
using Landfall.Common;
using Landfall.Core;
using UnityEngine;

namespace Landfall.Play
{
    /// <summary>
    /// Root of the chart-table objects (globe, plotting sheet, sight slips) and the navigator's working. Owner: desk team.
    /// Lives under <c>World.BoatRoot</c> at the <see cref="DeskLayout"/> layout. Binds the globe to World both ways (true position,
    /// GP dots, terminator, highlight, rolling by hand) and shows the navigator's sights and fix on the slips, the sheet
    /// and the globe.
    /// </summary>
    [DefaultExecutionOrder(-50)]   // before the globe's LateUpdate pushes its state
    public sealed class DeskRoot : MonoBehaviour
    {
        /// <summary>Debug key: desk.standin=1 builds a plain table top for desk-only screenshots.</summary>
        public const string KeyStandIn = "desk.standin";

        /// <summary>Half length of each line of position drawn on the sheet, nautical miles.</summary>
        public const double LopHalfLengthNm = SheetDemo.LopHalfLengthNm;

        /// <summary>Star GPs are fully recomputed from World when UT has moved this far (days) or on a time jump; in
        /// between they turn with GHA Aries (SHA and Dec change by well under 0.1″ in it).</summary>
        const double StarRefreshDays = 1.0;

        public Rig Rig { get; private set; }
        public Globe Globe { get; private set; }
        public PlottingSheet Sheet { get; private set; }
        public SightSlips Slips { get; private set; }
        public Navigator Navigator { get; private set; }

        World m_World;
        PlayRoot m_Play;
        readonly List<GlobeDot> m_Dots = new List<GlobeDot>();
        readonly List<SkyTarget> m_DotTargets = new List<SkyTarget>();
        double[] m_StarLon0 = Array.Empty<double>();
        double m_StarsUt = double.NaN, m_StarsAries;
        bool m_HasDr;
        double m_DrLat, m_DrLon;

        public static DeskRoot Install(Rig rig, Transform parent)
        {
            var world = World.Instance;
            var go = new GameObject("Desk");
            go.transform.SetParent(world != null ? world.BoatRoot : parent, false);
            var root = go.AddComponent<DeskRoot>();
            root.Rig = rig;
            root.m_World = world;
            root.m_Play = parent != null ? parent.GetComponentInParent<PlayRoot>() : null;
            if (DebugHooks.GetBool(KeyStandIn)) root.BuildStandInTable();
            root.Globe = Globe.Create(go.transform, rig);
            root.Sheet = PlottingSheet.Create(go.transform, rig);
            root.Slips = SightSlips.Create(go.transform, rig);
            root.Navigator = Navigator.Create(go.transform);
            root.Navigator.SightsChanged += root.ShowSights;
            root.Navigator.FixChanged += root.ShowFix;
            root.Slips.LimbTouched += root.Navigator.FlipLimb;
            if (world != null) root.BindWorld();
            root.Navigator.ApplyDemoKey();
            return root;
        }

        void Start() => TryBindSextant();

        /// <summary>Binds the navigator to <c>PlayRoot.Instruments.Sextant</c> once that property exists and is set
        /// (looked up by name so this compiles before the instruments team's sextant lands).</summary>
        public bool TryBindSextant()
        {
            if (Navigator.IsBound || m_Play == null || m_Play.Instruments == null) return Navigator.IsBound;
            var prop = m_Play.Instruments.GetType().GetProperty("Sextant", BindingFlags.Public | BindingFlags.Instance);
            if (prop != null && prop.GetValue(m_Play.Instruments) is ISextant sextant) Navigator.Bind(sextant);
            return Navigator.IsBound;
        }

        // ---------------------------------------------------------------- ghost circle

        /// <summary>Shows the ghost circle of equal altitude for a sextant reading of a target now: the reading worked
        /// to Ho exactly as a marked sight would be (the inferred limb for the Sun and Moon). Clears it when the target is
        /// not navigational.</summary>
        public void SetGhost(SkyTarget target, double readingDeg)
        {
            if (m_World == null || !target.IsNavigational) { ClearGhost(); return; }
            var limb = SightMark.InferLimb(target, readingDeg);
            var s = Navigator.Work(new SightMark(target, readingDeg, m_World.ChronometerTime, m_World.HeightOfEyeM, limb));
            if (!s.Reduced) { ClearGhost(); return; }
            Globe.SetGhostCircle(new GlobeCircle(s.Circle.GpLatDeg, s.Circle.GpLonDeg, s.Circle.RadiusDeg, Globe.GhostColor, 1f));
        }

        public void ClearGhost() => Globe.ClearGhostCircle();

        // ---------------------------------------------------------------- globe <-> World

        void BindWorld()
        {
            var w = m_World;
            Globe.ApplyOwnDrag = false;
            Globe.HighlightOnTouch = false;
            Globe.PositionDragged += (lat, lon) => w.SetPosition(lat, lon);
            Globe.DotTouched += key => w.Highlight = TargetOfKey(key);
            w.PositionChanged += OnPositionChanged;
            w.HighlightChanged += OnHighlightChanged;
            w.TimeJumped += OnTimeJumped;

            for (int i = 0; i < NavStars.Count; i++)
            {
                var t = SkyTarget.NavStar(i);
                if (t == SkyTarget.None) continue;
                m_Dots.Add(new GlobeDot(i, NavStars.Names[i], 0, 0, (float)NavStars.All[i].Vmag, GlobeDotKind.Star));
                m_DotTargets.Add(t);
            }
            m_StarLon0 = new double[m_Dots.Count];
            for (int b = 0; b < World.BodyCount; b++)
            {
                var body = (NavBody)b;
                var kind = body == NavBody.Sun ? GlobeDotKind.Sun : body == NavBody.Moon ? GlobeDotKind.Moon : GlobeDotKind.Planet;
                m_Dots.Add(new GlobeDot(Globe.BodyKeyBase + b, w.Name(SkyTarget.Body(body)), 0, 0, (float)w.Frame.Bodies[b].Magnitude, kind));
                m_DotTargets.Add(SkyTarget.Body(body));
            }
            UpdateGlobe();
            Globe.SetDots(m_Dots);
            OnPositionChanged();
            OnHighlightChanged();
            PushDr();
        }

        void OnDestroy()
        {
            if (m_World == null) return;
            m_World.PositionChanged -= OnPositionChanged;
            m_World.HighlightChanged -= OnHighlightChanged;
            m_World.TimeJumped -= OnTimeJumped;
        }

        void OnPositionChanged() => Globe.SetPosition(m_World.LatitudeDeg, m_World.LongitudeDeg);

        void OnHighlightChanged() => Globe.Highlight = KeyOf(m_World.Highlight);

        void OnTimeJumped() => m_StarsUt = double.NaN;

        static int KeyOf(SkyTarget t) =>
            t.Kind == SkyTargetKind.Body ? Globe.BodyKeyBase + t.Id : t.Kind == SkyTargetKind.Star ? t.NavStarIndex : -1;

        static SkyTarget TargetOfKey(int key) =>
            key >= Globe.BodyKeyBase ? SkyTarget.Body((NavBody)(key - Globe.BodyKeyBase)) : key >= 0 ? SkyTarget.NavStar(key) : SkyTarget.None;

        void LateUpdate()
        {
            if (m_World == null) return;
            UpdateGlobe();
            Globe.MoveDots(m_Dots);
            PushDr();
        }

        // GP of every dot from World.GeographicalPosition; the night side from the Sun's GP.
        void UpdateGlobe()
        {
            var w = m_World;
            double aries = w.Frame.GhaAriesDeg;
            bool full = double.IsNaN(m_StarsUt) || Math.Abs(w.UtDays - m_StarsUt) > StarRefreshDays;
            if (full) { m_StarsUt = w.UtDays; m_StarsAries = aries; }
            for (int i = 0; i < m_Dots.Count; i++)
            {
                var d = m_Dots[i];
                var t = m_DotTargets[i];
                if (t.Kind == SkyTargetKind.Star && !full)
                    d.LonDeg = Angles.Norm180(m_StarLon0[i] - (aries - m_StarsAries));
                else
                {
                    w.GeographicalPosition(t, out d.LatDeg, out d.LonDeg);
                    if (t.Kind == SkyTargetKind.Star) m_StarLon0[i] = d.LonDeg;
                }
                m_Dots[i] = d;
            }
            w.GeographicalPosition(SkyTarget.Body(NavBody.Sun), out double sunLat, out double sunLon);
            Globe.SetSun(sunLat, sunLon);
        }

        // ---------------------------------------------------------------- navigator -> slips, sheet, globe

        void PushDr()
        {
            if (m_World == null) return;
            double lat = m_World.DrLatitudeDeg, lon = m_World.DrLongitudeDeg;
            if (m_HasDr && lat == m_DrLat && lon == m_DrLon) return;
            m_HasDr = true; m_DrLat = lat; m_DrLon = lon;
            Sheet.SetDr(lat, lon);
            Sheet.SetView(lat, lon);
        }

        void ShowSights()
        {
            PushDr();
            var sights = Navigator.Sights;
            var sheet = new List<SheetSight>(sights.Count);
            var circles = new List<GlobeCircle>(sights.Count);
            Slips.SetCount(sights.Count);
            for (int i = 0; i < sights.Count; i++)
            {
                var s = sights[i];
                var ink = DeskPalette.Ink(i);
                Slips.SetContent(i, SlipContentOf(s, ink));
                if (!s.Reduced) continue;
                circles.Add(new GlobeCircle(s.Circle.GpLatDeg, s.Circle.GpLonDeg, s.Circle.RadiusDeg, ink));
                var lop = s.Lop;
                lop.EndPoints(LopHalfLengthNm, out double a1, out double o1, out double a2, out double o2);
                sheet.Add(new SheetSight
                {
                    Label = s.Name, ColourIndex = i,
                    GpLatDeg = s.Circle.GpLatDeg, GpLonDeg = s.Circle.GpLonDeg, RadiusDeg = s.Circle.RadiusDeg,
                    ApLatDeg = lop.ApLatDeg, ApLonDeg = lop.ApLonDeg, ZnDeg = lop.ZnDeg, InterceptNm = lop.InterceptNm,
                    FootLatDeg = lop.FootLatDeg, FootLonDeg = lop.FootLonDeg,
                    Lop1LatDeg = a1, Lop1LonDeg = o1, Lop2LatDeg = a2, Lop2LonDeg = o2,
                });
            }
            Sheet.SetSights(sheet);
            Globe.SetCircles(circles);
        }

        void ShowFix()
        {
            if (Navigator.HasFix) Sheet.SetFix(Navigator.Fix.LatDeg, Navigator.Fix.LonDeg);
            else Sheet.ClearFix();
        }

        internal static SlipContent SlipContentOf(NavigatorSight s, Color ink)
        {
            var worked = new SlipDemo.Sight
            {
                Name = s.Name, Utc = s.Mark.ChronometerTime, Sextant = s.Sextant, Breakdown = s.Breakdown,
                GhaDeg = s.GhaDeg, DecDeg = s.DecDeg, LhaDeg = s.LhaDeg,
                HcDeg = s.Lop.HcDeg, ZnDeg = s.Lop.ZnDeg, InterceptNm = s.Lop.InterceptNm,
                ShowSemiDiameter = s.ShowSemiDiameter, ShowParallax = s.ShowParallax,
            };
            var c = SlipDemo.ToContent(worked, ink);
            if (!s.Reduced) c.Gha = c.Dec = c.Lha = c.Hc = c.Zn = c.Intercept = null;
            return c;
        }

        // ---------------------------------------------------------------- stand-in table

        // Stand-in until the instruments team's table lands. Screenshots only.
        void BuildStandInTable()
        {
            var top = GameObject.CreatePrimitive(PrimitiveType.Cube);
            top.name = "Table (stand-in)";
            top.transform.SetParent(transform, false);
            const float thickness = 0.03f;
            top.transform.localPosition = new Vector3(
                (DeskLayout.TableMinX + DeskLayout.TableMaxX) * 0.5f,
                DeskLayout.TableTopY - thickness * 0.5f - 0.0005f,
                (DeskLayout.TableMinZ + DeskLayout.TableMaxZ) * 0.5f);
            top.transform.localScale = new Vector3(DeskLayout.TableMaxX - DeskLayout.TableMinX, thickness, DeskLayout.TableMaxZ - DeskLayout.TableMinZ);
            Destroy(top.GetComponent<Collider>());
            var r = top.GetComponent<Renderer>();
            var m = Resources.Load<Material>("LandfallPlaceholder/Deck");
            if (m != null) { m = new Material(m); m.color = new Color(0.20f, 0.13f, 0.09f); r.sharedMaterial = m; }
        }
    }
}
