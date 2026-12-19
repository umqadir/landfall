using System;
using Landfall.Core;
using UnityEngine;

namespace Landfall.Common
{
    /// <summary>
    /// The shared runtime state everything reads: true position and time, the boat frame, instrument truth,
    /// the navigator's DR, the star field and the per-frame sky. One instance, created first by SkyRoot.Install.
    /// World axes are the local horizon frame of the true position: +X east, +Y up, +Z true north, so Core's horizon
    /// frame is the world frame. Every place, altitude and azimuth comes from Core (SkySnapshot, Sky, Visibility).
    /// Refraction everywhere is Core's for TemperatureC and PressureHpa × RefractionScale: Core's refraction is
    /// R = f R0 with f = 0.28 P / (T + 273), so scaling the pressure scales it exactly.
    /// </summary>
    [DefaultExecutionOrder(-900)]
    public sealed class World : MonoBehaviour
    {
        public const double DefaultLatitudeDeg = 40.0, DefaultLongitudeDeg = -40.0;
        public const string KeyHeading = "heading", KeyTimeScale = "timescale", KeyEye = "eye", KeyRefraction = "refraction";

        /// <summary>Star directions and illuminated fractions are refreshed when UT has moved this far (days); star
        /// directions change by under 0.01″ in it, the Moon's illuminated fraction by under 0.002.</summary>
        const double StarRefreshDays = 0.01;

        /// <summary>Margin added to the pick radius for the unrefracted first pass over the catalog, degrees.</summary>
        const float PickRefractionMarginDeg = 1.5f;

        static readonly CosineKitty.Body[] s_EngineBody =
        {
            CosineKitty.Body.Sun, CosineKitty.Body.Moon, CosineKitty.Body.Venus,
            CosineKitty.Body.Mars, CosineKitty.Body.Jupiter, CosineKitty.Body.Saturn,
        };

        public static World Instance { get; private set; }

        static int[] s_NavOfField = Array.Empty<int>();
        static int[] s_FieldOfNav = Array.Empty<int>();

        Rig m_Rig;
        readonly SkySnapshot m_Sky = new SkySnapshot();
        readonly double[] m_Illuminated = new double[BodyCount];
        double m_UtDays, m_StarsUt = double.NaN;
        double? m_EyeOverride;
        SkyTarget m_Highlight;

        public Transform BoatRoot { get; private set; }

        // Truth.
        public double LatitudeDeg { get; private set; } = DefaultLatitudeDeg;
        public double LongitudeDeg { get; private set; } = DefaultLongitudeDeg;   // east +
        public DateTime Utc => UtTime.ToDateTime(m_UtDays);
        public double UtDays => m_UtDays;                                          // Core "ut"
        public double TimeScale { get; set; } = 1.0;                               // 1 real time, 0 frozen
        public double BoatHeadingDeg { get; private set; }
        public double DeckHeightM { get; set; } = 2.0;
        public double TemperatureC { get; set; } = Corrections.StandardTemperatureC;
        public double PressureHpa { get; set; } = Corrections.StandardPressureHpa;
        public double RefractionScale { get; set; } = 1.0;

        /// <summary>Deck height + head height above the deck floor, live; the "eye" debug key overrides it.</summary>
        public double HeightOfEyeM
        {
            get
            {
                if (m_EyeOverride.HasValue) return m_EyeOverride.Value;
                double head = m_Rig != null && m_Rig.Head != null ? BoatRoot.InverseTransformPoint(m_Rig.Head.position).y : 0.0;
                return Math.Max(0.0, DeckHeightM + head);
            }
        }

        // Instrument truth. The chronometer shows Utc + error; the error grows at the rate as simulated time passes.
        public double ChronometerErrorSec { get; set; }
        public double ChronometerRateSecPerDay { get; set; }
        public DateTime ChronometerTime => Utc.AddSeconds(ChronometerErrorSec);
        public double SextantIndexErrorArcmin { get; set; }

        // What the navigator believes.
        public double DrLatitudeDeg { get; set; } = DefaultLatitudeDeg;
        public double DrLongitudeDeg { get; set; } = DefaultLongitudeDeg;

        public event Action TimeJumped;
        public event Action PositionChanged;
        public event Action HighlightChanged;

        /// <summary>The current frame, computed in Update (order -900) before anything else reads it.</summary>
        public SkyFrame Frame { get; private set; }

        /// <summary>Core star field; DirectionsOfDate are for the current time. The navigational stars' entries hold
        /// Core's apparent place of the Hipparcos star (StarPlace), the one Sky.Star reduces, not the BSC5 entry.</summary>
        public StarField Stars { get; private set; }

        /// <summary>Increases every time Stars.DirectionsOfDate is refilled (not every frame).</summary>
        public int StarsVersion { get; private set; }

        public SkyTarget Highlight
        {
            get => m_Highlight;
            set
            {
                if (m_Highlight == value) return;
                m_Highlight = value;
                HighlightChanged?.Invoke();
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Instance = null;
            s_NavOfField = Array.Empty<int>();
            s_FieldOfNav = Array.Empty<int>();
        }

        /// <summary>Creates the World and BoatRoot and moves the XR Origin under BoatRoot. Called by SkyRoot.Install.</summary>
        public static World Create(Rig rig)
        {
            if (Instance != null) return Instance;
            var go = new GameObject("World");
            var w = go.AddComponent<World>();
            w.m_Rig = rig;
            w.BoatRoot = new GameObject("BoatRoot").transform;
            if (rig != null) rig.Origin.transform.SetParent(w.BoatRoot, false);

            var data = Resources.Load<WorldData>(WorldData.ResourcePath);
            if (data == null || data.BrightStars == null)
                throw new InvalidOperationException("World: Resources/" + WorldData.ResourcePath + " is missing; run Landfall.Common.Editor.WorldDataBuilder.Build.");
            w.Stars = new StarField(BrightStarCatalog.Parse(data.BrightStars.text));
            s_FieldOfNav = w.Stars.NavStarFieldIndex;
            s_NavOfField = new int[w.Stars.Count];
            for (int i = 0; i < s_NavOfField.Length; i++) s_NavOfField[i] = -1;
            for (int k = 0; k < s_FieldOfNav.Length; k++)
                if (s_FieldOfNav[k] >= 0) s_NavOfField[s_FieldOfNav[k]] = k;

            w.m_UtDays = UtTime.FromDateTime(DebugHooks.UtcOverride ?? DateTime.UtcNow);
            if (DebugHooks.LatitudeDeg.HasValue) w.LatitudeDeg = w.DrLatitudeDeg = DebugHooks.LatitudeDeg.Value;
            if (DebugHooks.LongitudeDeg.HasValue) w.LongitudeDeg = w.DrLongitudeDeg = Angles.Norm180(DebugHooks.LongitudeDeg.Value);
            foreach (var kv in DebugHooks.All) w.ApplyHook(kv.Key, kv.Value, initial: true);
            DebugHooks.Changed += w.OnHookChanged;

            Instance = w;
            w.ComputeFrame();
            return w;
        }

        void OnDestroy()
        {
            DebugHooks.Changed -= OnHookChanged;
            if (Instance == this) Instance = null;
        }

        // ------------------------------------------------------------------ mutators

        /// <summary>Jumps to a time. Raises TimeJumped.</summary>
        public void SetTime(DateTime utc)
        {
            m_UtDays = UtTime.FromDateTime(utc);
            ComputeFrame();
            TimeJumped?.Invoke();
        }

        /// <summary>Continuous drag: moves time by deltaSeconds without raising TimeJumped. The chronometer error
        /// does not accumulate rate over a scrub.</summary>
        public void ScrubTime(double deltaSeconds)
        {
            m_UtDays += deltaSeconds / 86400.0;
            ComputeFrame();
        }

        /// <summary>Moves the true position (north +, east +). Raises PositionChanged. Does not touch the DR.</summary>
        public void SetPosition(double latDeg, double lonDeg)
        {
            LatitudeDeg = Math.Max(-90.0, Math.Min(90.0, latDeg));
            LongitudeDeg = Angles.Norm180(lonDeg);
            ComputeFrame();
            PositionChanged?.Invoke();
        }

        /// <summary>True bearing of BoatRoot +Z (the way the player faces at the table).</summary>
        public void SetHeading(double deg)
        {
            BoatHeadingDeg = Angles.Norm360(deg);
            BoatRoot.rotation = Quaternion.Euler(0f, (float)BoatHeadingDeg, 0f);
        }

        void Update()
        {
            double dtDays = Time.deltaTime * TimeScale / 86400.0;
            if (dtDays != 0.0)
            {
                m_UtDays += dtDays;
                ChronometerErrorSec += ChronometerRateSecPerDay * dtDays;
            }
            ComputeFrame();
        }

        void ComputeFrame()
        {
            double eye = HeightOfEyeM;
            var observer = new Observer(LatitudeDeg, LongitudeDeg, eye, TemperatureC, PressureHpa * RefractionScale);
            SkySnapshot sky = m_Sky;
            sky.Update(m_UtDays, observer);
            if (double.IsNaN(m_StarsUt) || Math.Abs(m_UtDays - m_StarsUt) > StarRefreshDays)
            {
                StarEpoch epoch = sky.StarEpoch;
                Stars.Update(in epoch);
                float[] d = Stars.DirectionsOfDate;
                for (int k = 0; k < s_FieldOfNav.Length; k++)
                {
                    int i = s_FieldOfNav[k];
                    if (i < 0) continue;
                    Vec3d v = StarPlace.ApparentOfDate(in NavStars.All[k], in epoch);
                    d[3 * i] = (float)v.X; d[3 * i + 1] = (float)v.Y; d[3 * i + 2] = (float)v.Z;
                }
                var time = new CosineKitty.AstroTime(m_UtDays);
                m_Illuminated[0] = 1.0;
                for (int b = 1; b < BodyCount; b++)
                    m_Illuminated[b] = CosineKitty.Astronomy.Illumination(s_EngineBody[b], time).phase_fraction;
                m_StarsUt = m_UtDays;
                StarsVersion++;
            }

            Mat3d m = sky.EquatorToHorizon;
            var f = new SkyFrame
            {
                UtDays = m_UtDays,
                GhaAriesDeg = sky.GhaAries,
                DipArcmin = Corrections.DipArcmin(eye),
                HeightOfEyeM = eye,
                EquatorToHorizon = m,
                EquatorToWorld = new Matrix4x4(
                    new Vector4((float)m.M00, (float)m.M10, (float)m.M20, 0f),
                    new Vector4((float)m.M01, (float)m.M11, (float)m.M21, 0f),
                    new Vector4((float)m.M02, (float)m.M12, (float)m.M22, 0f),
                    new Vector4(0f, 0f, 0f, 1f)),
                Bodies = new BodyState[BodyCount],
                SunAltTrueDeg = sky.SunAltitude,
                Twilight = sky.Twilight,
            };
            Vec3d sunDir = sky.BodyDirection(NavBody.Sun, false);
            for (int i = 0; i < BodyCount; i++)
            {
                var body = (NavBody)i;
                BodyAlmanac a = sky.AlmanacOf(body);
                Horizontal h = sky.Body(body);
                Vec3d app = sky.BodyDirection(body, true);
                f.Bodies[i] = new BodyState
                {
                    GhaDeg = a.Gha, DecDeg = a.Dec, SdArcmin = a.SdArcmin, HpArcmin = a.HpArcmin, Magnitude = a.Magnitude,
                    AltTrueDeg = h.AltTrue, AltApparentDeg = h.AltApparent, AzimuthDeg = h.Azimuth,
                    SdTopocentricArcmin = h.SemiDiameterArcmin,
                    Direction = ToVector(app),
                    IlluminatedFraction = m_Illuminated[i],
                    BrightLimbAngleDeg = body == NavBody.Sun ? double.NaN : BrightLimbAngle(m, sky.BodyDirection(body, false), sunDir),
                };
            }
            BodyState moon = f.Bodies[(int)NavBody.Moon];
            f.LimitingMagnitude = Visibility.LimitingMagnitude(f.SunAltTrueDeg, moon.AltTrueDeg, moon.IlluminatedFraction);
            f.HorizonContrast = Visibility.HorizonContrast(f.SunAltTrueDeg, moon.AltTrueDeg, moon.IlluminatedFraction);
            Frame = f;
        }

        /// <summary>Position angle of the bright limb's midpoint (the great circle toward the Sun) from the north point of
        /// the disc through east, degrees [0, 360), from horizon-frame directions of the body and the Sun.</summary>
        static double BrightLimbAngle(in Mat3d equatorToHorizon, in Vec3d bodyHorizon, in Vec3d sunHorizon)
        {
            Mat3d toEquator = equatorToHorizon.Transposed;
            Vec3d b = toEquator.Mul(bodyHorizon), s = toEquator.Mul(sunHorizon);
            var pole = new Vec3d(0.0, 0.0, 1.0);
            Vec3d north = pole - b * b.Z, east = Vec3d.Cross(pole, b);
            return Angles.Norm360(Angles.Atan2d(Vec3d.Dot(s, east), Vec3d.Dot(s, north)));
        }

        static Vector3 ToVector(in Vec3d v) => new Vector3((float)v.X, (float)v.Y, (float)v.Z);

        public const int BodyCount = 6; // NavBody: Sun, Moon, Venus, Mars, Jupiter, Saturn

        // ------------------------------------------------------------------ queries for the current frame

        /// <summary>Apparent place, world, unit; zero for None.</summary>
        public Vector3 Direction(SkyTarget t)
        {
            switch (t.Kind)
            {
                case SkyTargetKind.Body: return Frame.Bodies[t.Id].Direction;
                case SkyTargetKind.Star:
                    Horizontal h = AltAz(t);
                    return ToVector(Sky.Direction(h.AltApparent, h.Azimuth));
                default: return Vector3.zero;
            }
        }

        /// <summary>Topocentric true and apparent altitude and azimuth (Core). Bodies and navigational stars are Core's
        /// SkySnapshot places; other stars are the catalog place of date through Sky.FromGhaDec. NaN for None.</summary>
        public Horizontal AltAz(SkyTarget t)
        {
            switch (t.Kind)
            {
                case SkyTargetKind.Body: return m_Sky.Body(t.AsBody);
                case SkyTargetKind.Star:
                    int nav = t.NavStarIndex;
                    if (nav >= 0) return m_Sky.Star(nav);
                    float[] d = Stars.DirectionsOfDate;
                    new Vec3d(d[3 * t.Id], d[3 * t.Id + 1], d[3 * t.Id + 2]).ToSpherical(out double ra, out double dec);
                    return Sky.FromGhaDec(Angles.Norm360(m_Sky.GhaAries - ra), dec, 0.0, m_Sky.Observer);
                default:
                    return new Horizontal(double.NaN, double.NaN, double.NaN, double.NaN, double.NaN, double.NaN);
            }
        }

        /// <summary>Geographical position: latitude = declination, longitude = −GHA (east +), of date.</summary>
        public void GeographicalPosition(SkyTarget t, out double latDeg, out double lonDeg)
        {
            double gha;
            switch (t.Kind)
            {
                case SkyTargetKind.Body:
                    BodyState b = Frame.Bodies[t.Id];
                    gha = b.GhaDeg; latDeg = b.DecDeg;
                    break;
                case SkyTargetKind.Star:
                    int nav = t.NavStarIndex;
                    if (nav >= 0)
                    {
                        Almanac.Star(nav, m_UtDays, out double sha, out latDeg);
                        gha = Frame.GhaAriesDeg + sha;
                    }
                    else
                    {
                        float[] d = Stars.DirectionsOfDate;
                        new Vec3d(d[3 * t.Id], d[3 * t.Id + 1], d[3 * t.Id + 2]).ToSpherical(out double ra, out latDeg);
                        gha = Frame.GhaAriesDeg - ra;
                    }
                    break;
                default:
                    latDeg = lonDeg = double.NaN;
                    return;
            }
            lonDeg = Angles.Norm180(-gha);
        }

        /// <summary>"Vega", "Moon"; the catalog designation or empty for other stars.</summary>
        public string Name(SkyTarget t)
        {
            switch (t.Kind)
            {
                case SkyTargetKind.Body: return t.AsBody.ToString();
                case SkyTargetKind.Star:
                    int nav = t.NavStarIndex;
                    return nav >= 0 ? NavStars.Names[nav] : (Stars.Stars[t.Id].Name ?? "");
                default: return "";
            }
        }

        public double Magnitude(SkyTarget t)
        {
            switch (t.Kind)
            {
                case SkyTargetKind.Body: return Frame.Bodies[t.Id].Magnitude;
                case SkyTargetKind.Star: return Stars.Magnitudes[t.Id];
                default: return double.NaN;
            }
        }

        /// <summary>Above the sea horizon (any part of the disc, apparent) and brighter than the zenith limiting magnitude now.</summary>
        public bool IsVisible(SkyTarget t)
        {
            if (t.Kind == SkyTargetKind.None || !(Magnitude(t) < Frame.LimitingMagnitude)) return false;
            Horizontal h = AltAz(t);
            return h.AltApparent + h.SemiDiameterArcmin / 60.0 > -Frame.DipArcmin / 60.0;
        }

        /// <summary>Nearest visible target within maxAngleDeg of a world direction (apparent places).</summary>
        public bool Pick(Vector3 worldDirection, float maxAngleDeg, bool navigationalOnly, out SkyTarget t)
        {
            t = SkyTarget.None;
            if (worldDirection.sqrMagnitude < 1e-12f) return false;
            Vector3 w = worldDirection.normalized;
            float bestDot = Mathf.Cos(Mathf.Clamp(maxAngleDeg, 0f, 180f) * Mathf.Deg2Rad);
            SkyTarget best = SkyTarget.None;

            for (int i = 0; i < BodyCount; i++) Consider(SkyTarget.Body((NavBody)i));
            if (navigationalOnly)
            {
                for (int k = 0; k < s_FieldOfNav.Length; k++)
                    if (s_FieldOfNav[k] >= 0) Consider(SkyTarget.Star(s_FieldOfNav[k]));
            }
            else
            {
                // First pass on unrefracted directions with a margin for refraction, then the exact test.
                float coarse = Mathf.Cos(Mathf.Min(maxAngleDeg + PickRefractionMarginDeg, 180f) * Mathf.Deg2Rad);
                Matrix4x4 m = Frame.EquatorToWorld;
                float[] d = Stars.DirectionsOfDate;
                float[] mag = Stars.Magnitudes;
                for (int i = 0; i < Stars.Count; i++)
                {
                    if (!(mag[i] < Frame.LimitingMagnitude)) continue;
                    Vector3 v = m.MultiplyVector(new Vector3(d[3 * i], d[3 * i + 1], d[3 * i + 2]));
                    if (Vector3.Dot(v, w) >= coarse) Consider(SkyTarget.Star(i));
                }
            }
            t = best;
            return best.Kind != SkyTargetKind.None;

            void Consider(SkyTarget c)
            {
                if (!IsVisible(c)) return;
                float dot = Vector3.Dot(Direction(c), w);
                if (dot > bestDot) { bestDot = dot; best = c; }
            }
        }

        internal static int NavIndexOfFieldStar(int fieldIndex) =>
            (uint)fieldIndex < (uint)s_NavOfField.Length ? s_NavOfField[fieldIndex] : -1;

        internal static int FieldIndexOfNavStar(int navIndex) =>
            (uint)navIndex < (uint)s_FieldOfNav.Length ? s_FieldOfNav[navIndex] : -1;

        // ------------------------------------------------------------------ debug hooks

        void OnHookChanged(string key, string value)
        {
            if (this == null) { DebugHooks.Changed -= OnHookChanged; return; }   // destroyed without OnDestroy (edit mode)
            ApplyHook(key, value, initial: false);
        }

        void ApplyHook(string key, string value, bool initial)
        {
            switch (key.ToLowerInvariant())
            {
                case DebugHooks.KeyUtc:
                    if (!initial && DebugHooks.UtcOverride.HasValue) SetTime(DebugHooks.UtcOverride.Value);
                    break;
                case DebugHooks.KeyLatitude:
                case DebugHooks.KeyLongitude:
                    if (!initial)
                        SetPosition(DebugHooks.LatitudeDeg ?? LatitudeDeg, DebugHooks.LongitudeDeg ?? LongitudeDeg);
                    break;
                case KeyHeading: SetHeading(DebugHooks.GetDouble(KeyHeading, 0.0)); break;
                case KeyTimeScale: TimeScale = DebugHooks.GetDouble(KeyTimeScale, 1.0); break;
                case KeyEye:
                    m_EyeOverride = DebugHooks.TryGet(KeyEye, out _) ? DebugHooks.GetDouble(KeyEye, DeckHeightM + 1.6) : (double?)null;
                    break;
                case KeyRefraction:
                    // A number scales refraction; off/false/0 removes the air, on/true or removing the key restores it.
                    RefractionScale = DebugHooks.GetDouble(KeyRefraction, DebugHooks.GetBool(KeyRefraction, true) ? 1.0 : 0.0);
                    break;
            }
        }
    }
}
