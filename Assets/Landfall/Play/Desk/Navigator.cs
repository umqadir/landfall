using System;
using System.Collections.Generic;
using Landfall.Common;
using Landfall.Core;
using UnityEngine;

namespace Landfall.Play
{
    /// <summary>One marked sight as the navigator works it, every number from Core.</summary>
    public sealed class NavigatorSight
    {
        public SightMark Mark;
        /// <summary>Body name, or "?" when the mark has no navigational target (then only Hs to Ho are worked).</summary>
        public string Name;
        /// <summary>True when the target is a navigational star or body, so GHA, Dec, Hc, Zn and the LOP are filled.</summary>
        public bool Reduced;
        /// <summary>Chronometer time taken as UT (the navigator assumes the chronometer is right).</summary>
        public double Ut;
        public SextantSight Sextant;
        public SightBreakdown Breakdown;
        public double GhaDeg, DecDeg, LhaDeg;
        /// <summary>Core sight (UT, GHA, Dec, Ho) as the least-squares fix takes it.</summary>
        public Sight Sight;
        /// <summary>Hc, Zn, intercept and foot from the assumed position (the DR when the sight was worked).</summary>
        public Lop Lop;
        /// <summary>Circle of equal altitude: GP and radius 90° − Ho.</summary>
        public AltitudeCircle Circle;
        public bool ShowSemiDiameter, ShowParallax;
    }

    /// <summary>
    /// Turns each <see cref="SightMark"/> into a reduced sight with Core and keeps the sight list and the least-squares
    /// fix. Almanac GHA and Dec at the mark's chronometer time (the chronometer is assumed right),
    /// <c>Corrections.Reduce</c> with <c>World.SextantIndexErrorArcmin</c> and World's air, Hc and Zn at the DR as the
    /// assumed position, the line of position, and <c>PositionFix.LeastSquares</c> from the DR.
    /// <para>Debug key <c>sights=demo</c>: three marks made with Core for three well-spread navigational stars at the true
    /// position and time, with the DR set a few miles off the truth so the intercepts show.</para>
    /// </summary>
    public sealed class Navigator : MonoBehaviour
    {
        public const string KeySights = "sights";

        /// <summary>Most sights kept; the oldest goes first.</summary>
        public const int MaxSights = 6;

        readonly List<NavigatorSight> m_Sights = new List<NavigatorSight>();
        Sight[] m_FixInput = new Sight[MaxSights];
        ISextant m_Sextant;

        public IReadOnlyList<NavigatorSight> Sights => m_Sights;

        /// <summary>True when two or more reduced sights cross well enough for a fix.</summary>
        public bool HasFix { get; private set; }
        public FixResult Fix { get; private set; }

        public event Action SightsChanged;
        public event Action FixChanged;

        public static Navigator Create(Transform parent)
        {
            var go = new GameObject("Navigator");
            go.transform.SetParent(parent, false);
            var n = go.AddComponent<Navigator>();
            DebugHooks.Changed += n.OnHookChanged;
            return n;
        }

        void OnDestroy()
        {
            DebugHooks.Changed -= OnHookChanged;
            Bind(null);
        }

        /// <summary>Takes sights from this sextant's <see cref="ISextant.SightMarked"/> (null unbinds).</summary>
        public void Bind(ISextant sextant)
        {
            if (m_Sextant != null) m_Sextant.SightMarked -= OnSightMarked;
            m_Sextant = sextant;
            if (m_Sextant != null) m_Sextant.SightMarked += OnSightMarked;
        }

        public bool IsBound => m_Sextant != null;

        void OnSightMarked(SightMark mark) => AddSight(mark);

        /// <summary>Reduces a mark and adds it to the list, then refits.</summary>
        public NavigatorSight AddSight(SightMark mark)
        {
            var s = Work(mark);
            if (m_Sights.Count >= MaxSights) m_Sights.RemoveAt(0);
            m_Sights.Add(s);
            SightsChanged?.Invoke();
            Refit();
            return s;
        }

        /// <summary>Flips a Sun or Moon sight between the lower and upper limb and works it again, then refits (the
        /// slip's limb mark, for when the inference was wrong). Other sights are left alone.</summary>
        public void FlipLimb(int index)
        {
            if ((uint)index >= (uint)m_Sights.Count) return;
            var m = m_Sights[index].Mark;
            if (m.Limb == Limb.Center) return;
            m_Sights[index] = Work(new SightMark(m.Target, m.HsDeg, m.ChronometerTime, m.HeightOfEyeM, m.Limb == Limb.Lower ? Limb.Upper : Limb.Lower));
            SightsChanged?.Invoke();
            Refit();
        }

        public void Clear()
        {
            m_Sights.Clear();
            SightsChanged?.Invoke();
            Refit();
        }

        /// <summary>Works a mark without keeping it (for the ghost circle).</summary>
        public NavigatorSight Work(in SightMark mark)
        {
            var w = World.Instance;
            double ie = w != null ? w.SextantIndexErrorArcmin : 0.0;
            double tempC = w != null ? w.TemperatureC : Corrections.StandardTemperatureC;
            double hpa = w != null ? w.PressureHpa : Corrections.StandardPressureHpa;
            double apLat = w != null ? w.DrLatitudeDeg : World.DefaultLatitudeDeg;
            double apLon = w != null ? w.DrLongitudeDeg : World.DefaultLongitudeDeg;

            var s = new NavigatorSight { Mark = mark, Ut = UtTime.FromDateTime(mark.ChronometerTime), Name = "?" };
            var t = mark.Target;
            double hs = mark.HsDeg, eye = mark.HeightOfEyeM;
            s.Sextant = SextantSight.Star(hs, ie, eye, tempC, hpa);
            if (t.Kind == SkyTargetKind.Star && t.NavStarIndex >= 0)
            {
                int nav = t.NavStarIndex;
                Almanac.Star(nav, s.Ut, out double sha, out s.DecDeg);
                s.GhaDeg = Angles.Norm360(Almanac.GhaAries(s.Ut) + sha);
                s.Name = NavStars.Names[nav];
                s.Reduced = true;
            }
            else if (t.Kind == SkyTargetKind.Body)
            {
                var body = t.AsBody;
                var a = Almanac.Body(body, s.Ut);
                s.GhaDeg = a.Gha; s.DecDeg = a.Dec;
                s.Name = body.ToString();
                s.Reduced = true;
                switch (body)
                {
                    case NavBody.Sun:
                        s.Sextant = SextantSight.Sun(hs, ie, eye, mark.Limb, a.SdArcmin, tempC, hpa);
                        s.ShowSemiDiameter = s.ShowParallax = true;
                        break;
                    case NavBody.Moon:
                        SightReduction.HcZn(apLat, a.Dec, SightReduction.Lha(a.Gha, apLon), out _, out double zn);
                        s.Sextant = SextantSight.Moon(hs, ie, eye, mark.Limb, a.HpArcmin, apLat, zn, tempC, hpa);
                        s.ShowSemiDiameter = s.ShowParallax = true;
                        break;
                    default:
                        s.Sextant = SextantSight.Planet(hs, ie, eye, a.HpArcmin, tempC, hpa);
                        s.ShowParallax = body == NavBody.Venus || body == NavBody.Mars;
                        break;
                }
            }

            s.Breakdown = Corrections.Reduce(s.Sextant);
            if (s.Reduced)
            {
                s.Sight = new Sight(s.Ut, s.GhaDeg, s.DecDeg, s.Breakdown.Ho);
                s.Lop = PositionFix.ComputeLop(s.Sight, apLat, apLon);
                s.LhaDeg = SightReduction.Lha(s.GhaDeg, apLon);
                s.Circle = AltitudeCircle.FromSight(s.GhaDeg, s.DecDeg, s.Breakdown.Ho);
            }
            return s;
        }

        void Refit()
        {
            int n = 0;
            foreach (var s in m_Sights) if (s.Reduced) m_FixInput[n++] = s.Sight;
            bool had = HasFix;
            HasFix = false;
            if (n >= 2)
            {
                var w = World.Instance;
                double lat = w != null ? w.DrLatitudeDeg : World.DefaultLatitudeDeg;
                double lon = w != null ? w.DrLongitudeDeg : World.DefaultLongitudeDeg;
                var fix = PositionFix.LeastSquares(m_FixInput, n, lat, lon);
                if (fix.Converged && !fix.IllConditioned) { Fix = fix; HasFix = true; }
            }
            if (HasFix || had) FixChanged?.Invoke();
        }

        // ---------------------------------------------------------------- sights=demo

        void OnHookChanged(string key, string value)
        {
            if (this == null || key == null) return;
            if (string.Equals(key, KeySights, StringComparison.OrdinalIgnoreCase)
                || ((string.Equals(key, DebugHooks.KeyUtc, StringComparison.OrdinalIgnoreCase)
                     || string.Equals(key, DebugHooks.KeyLatitude, StringComparison.OrdinalIgnoreCase)
                     || string.Equals(key, DebugHooks.KeyLongitude, StringComparison.OrdinalIgnoreCase)) && DemoRequested))
                ApplyDemoKey();
        }

        static bool DemoRequested => string.Equals(DebugHooks.Get(KeySights), "demo", StringComparison.OrdinalIgnoreCase);

        /// <summary>Runs the demo when sights=demo is set.</summary>
        public void ApplyDemoKey()
        {
            if (DemoRequested) AddDemoSights();
        }

        /// <summary>
        /// Clears the list, puts the DR a few miles off the true position, and adds three marks a perfect observer would
        /// make now of three well-spread navigational stars between 15° and 75° (Core: Hc at the true position,
        /// <c>Corrections.SimulateHs</c> with World's index error, height of eye and air). The marks are two minutes
        /// apart, the last at the current time; each carries the chronometer's reading at its instant.
        /// </summary>
        public void AddDemoSights()
        {
            var w = World.Instance;
            if (w == null) return;
            double lat = w.LatitudeDeg, lon = w.LongitudeDeg, eye = w.HeightOfEyeM;
            DateTime now = w.Utc;
            var stars = SlipDemo.PickStars(3, w.UtDays, lat, lon);

            m_Sights.Clear();
            w.DrLatitudeDeg = lat + SlipDemo.DrOffsetLatArcmin / 60.0;
            w.DrLongitudeDeg = Angles.Norm180(lon + SlipDemo.DrOffsetLonArcmin / 60.0);
            var instrument = SextantSight.Star(0.0, w.SextantIndexErrorArcmin, eye, w.TemperatureC, w.PressureHpa);
            for (int k = 0; k < stars.Count; k++)
            {
                DateTime utc = now.AddSeconds((k - (stars.Count - 1)) * 120.0);
                double ut = UtTime.FromDateTime(utc);
                Almanac.Star(stars[k], ut, out double sha, out double dec);
                double gha = Angles.Norm360(Almanac.GhaAries(ut) + sha);
                SightReduction.HcZn(lat, dec, SightReduction.Lha(gha, lon), out double ho, out _);
                double hs = Corrections.SimulateHs(instrument, ho);
                var mark = new SightMark(SkyTarget.NavStar(stars[k]), hs, utc.AddSeconds(w.ChronometerErrorSec), eye, Limb.Center);
                m_Sights.Add(Work(mark));
            }
            SightsChanged?.Invoke();
            Refit();
        }
    }
}
