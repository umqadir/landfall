using System;
using System.Collections.Generic;
using System.Globalization;
using Landfall.Common;
using Landfall.Core;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Landfall.Play
{
    /// <summary>
    /// The true-oriented glass globe on its stand. The position set by <see cref="SetPosition"/>
    /// is always on top and the axis points at the celestial pole, so the direction from the centre to a GP is the
    /// body's direction in the sky (see <see cref="GlobeOrientation"/>). Draws the graticule, coastlines, night side,
    /// GP dots with names on hover, circles of equal altitude and a ghost circle, all analytically anti-aliased.
    /// <para>Hands: grip with a hand at the glass and drag to roll the globe under the hand (raises
    /// <see cref="PositionDragged"/>; applied here too while <see cref="ApplyOwnDrag"/>); grip with both hands and pull
    /// them apart to zoom about the pin; bring a controller tip near a dot to show its name, touch it to raise
    /// <see cref="DotTouched"/>.</para>
    /// <para>Debug keys (read at Create and on change): <c>lat</c>, <c>lon</c> (default 40 N 40 W), <c>globe.zoom</c>,
    /// <c>globe.demo=1</c> (58 navigational stars and six bodies at <c>utc</c>, default 2026-11-23T21:30:00Z, from Core;
    /// keys: star index 0..57, bodies 100 + NavBody; the Sun's GP drives the night side), <c>globe.sun=lat/lon</c>,
    /// <c>globe.circles=lat/lon/radius|lat/lon/radius|...</c>, <c>globe.ghost=lat/lon/radius</c>,
    /// <c>globe.sights=Name/Name/...</c> (circles of equal altitude of those navigational stars or bodies through the
    /// current position at <c>utc</c>, from Core), <c>globe.highlight=key</c>, <c>globe.hover=key</c> (shows a hover
    /// label as if a hand were there). Numbers within an item are separated by '/', items by '|'.</para>
    /// </summary>
    public sealed class Globe : MonoBehaviour
    {
        public const string KeyZoom = "globe.zoom", KeyDemo = "globe.demo", KeySun = "globe.sun", KeyCircles = "globe.circles",
            KeyGhost = "globe.ghost", KeySights = "globe.sights", KeyHighlight = "globe.highlight", KeyHover = "globe.hover";

        /// <summary>Glass radius, metres.</summary>
        public const float Radius = DeskLayout.GlobeDiameter * 0.5f;
        public const float MaxZoom = 60f;
        /// <summary>Circles of equal altitude drawn at once (plus the ghost).</summary>
        public const int MaxCircles = 8;
        /// <summary>A controller tip within this distance of a dot shows its name.</summary>
        public const float HoverRadius = 0.02f;
        /// <summary>A controller tip within this distance of a dot touches it.</summary>
        public const float TouchRadius = 0.007f;
        /// <summary>A grip counts as holding the globe when the hand is within this distance of the glass.</summary>
        public const float GrabReach = 0.06f;
        /// <summary>Key of the dots built by globe.demo for bodies: 100 + (int)NavBody.</summary>
        public const int BodyKeyBase = 100;

        public static readonly DateTime DemoUtc = new DateTime(2026, 11, 23, 21, 30, 0, DateTimeKind.Utc);

        /// <summary>Phase A: apply drags here as well as raising <see cref="PositionDragged"/>. The owner turns it off when it
        /// routes the position through World.</summary>
        public bool ApplyOwnDrag = true;

        /// <summary>Phase A: touching a dot also sets <see cref="Highlight"/>.</summary>
        public bool HighlightOnTouch = true;

        /// <summary>Controller tip, metres along the hand's forward from its grip pose.</summary>
        public float TipOffset = 0.045f;

        /// <summary>Raised every frame a one-handed drag moves the position on top: (latitude, longitude east+), degrees.</summary>
        public event Action<double, double> PositionDragged;

        /// <summary>Raised once when a controller tip touches a dot: the dot's key.</summary>
        public event Action<int> DotTouched;

        /// <summary>Raised when the hovered dot changes: its key, or -1 when no dot is hovered.</summary>
        public event Action<int> DotHovered;

        public double LatitudeDeg => m_Lat;
        public double LongitudeDeg => m_Lon;

        /// <summary>Earth frame to horizon frame for the current position (<see cref="GlobeOrientation.EarthToHorizon"/>).</summary>
        public Mat3d EarthToHorizon => m_M;

        /// <summary>World-aligned frame at the centre of the glass (horizon frame: +X east, +Y up, +Z true north).</summary>
        public Transform TrueFrame => m_True;

        /// <summary>World position of the centre of the glass.</summary>
        public Vector3 Centre => m_True.position;

        /// <summary>1 = the true globe. Larger values magnify the map about the pin like a lens (see
        /// <see cref="GlobeOrientation.SurfaceToMap"/>). Setting it cancels <see cref="ZoomHome"/>.</summary>
        public float Zoom
        {
            get => m_Zoom;
            set { m_ZoomHoming = false; m_Zoom = Mathf.Clamp(float.IsNaN(value) ? 1f : value, 1f, MaxZoom); }
        }

        /// <summary>Key of the highlighted dot (lit, ringed and labelled), or -1.</summary>
        public int Highlight
        {
            get => m_HighlightKey;
            set => m_HighlightKey = value;
        }

        /// <summary>Key of the dot a hand is hovering over, or -1.</summary>
        public int HoveredKey => m_HoverKey;

        /// <summary>True while one hand rolls the globe.</summary>
        public bool IsRolling => m_Mode == Mode.Roll;

        /// <summary>True while both hands hold the globe for zooming.</summary>
        public bool IsZooming => m_Mode == Mode.Zoom;

        enum Mode { None, Roll, Zoom }

        Rig m_Rig;
        Transform m_True;
        double m_Lat = 40, m_Lon = -40;
        Mat3d m_M = GlobeOrientation.EarthToHorizon(40, -40);
        float m_Zoom = 1f;
        bool m_ZoomHoming;

        bool m_SunOn;
        Vec3d m_SunEarth;

        readonly GlobeCircle[] m_Circles = new GlobeCircle[MaxCircles];
        readonly Vec3d[] m_CircleEarth = new Vec3d[MaxCircles + 1];
        int m_CircleCount;
        bool m_GhostOn;
        GlobeCircle m_Ghost;
        readonly Vector4[] m_CircleData = new Vector4[MaxCircles + 1];
        readonly Vector4[] m_CircleColors = new Vector4[MaxCircles + 1];

        GlobeDot[] m_Dots = Array.Empty<GlobeDot>();
        Vec3d[] m_DotEarth = Array.Empty<Vec3d>();
        Vector3[] m_DotVerts = Array.Empty<Vector3>();
        Mesh m_DotMesh;
        MeshFilter m_DotFilter;
        int m_HighlightKey = -1;
        int m_HoverKey = -1, m_HoverIndex = -1;
        int m_ForcedHoverKey = -1;
        float m_HoverAmount;
        int m_TouchKey = -1;

        Material m_GlassBack, m_GlassFront, m_Lines, m_DotMat;
        MeshFilter m_CoastFilter;
        Mesh m_CoastMedium, m_CoastFine;
        CoastlineSet m_FineSet;
        bool m_FineLoaded;
        double m_FineLat, m_FineLon, m_FineRadius;

        InputAction m_LeftGrip, m_RightGrip;
        bool m_HoldLeft, m_HoldRight, m_PrevLeft, m_PrevRight;
        Mode m_Mode;
        Transform m_RollHand;
        Vec3d m_GrabEarth;
        float m_ZoomDist0, m_Zoom0;

        Label m_HighlightLabel, m_HoverLabel;
        TMP_FontAsset m_Font;

        static readonly int s_H2E = Shader.PropertyToID("_GlobeHorizonToEarth");
        static readonly int s_E2H = Shader.PropertyToID("_GlobeEarthToHorizon");
        static readonly int s_Lens = Shader.PropertyToID("_GlobeLens");
        static readonly int s_Sun = Shader.PropertyToID("_GlobeSun");
        static readonly int s_Grid = Shader.PropertyToID("_GlobeGrid");
        static readonly int s_Circles = Shader.PropertyToID("_GlobeCircles");
        static readonly int s_CircleColors = Shader.PropertyToID("_GlobeCircleColors");
        static readonly int s_CircleInfo = Shader.PropertyToID("_GlobeCircleInfo");
        static readonly int s_Land = Shader.PropertyToID("_GlobeLand");
        static readonly int s_LandMask = Shader.PropertyToID("_GlobeLandMask");
        bool m_LandBound;
        static readonly int s_DotState = Shader.PropertyToID("_GlobeDotState");

        // Distinct, calm colours for literal and demo circles (index order).
        static readonly Color[] s_Palette =
        {
            new Color(1.00f, 0.55f, 0.30f), new Color(0.40f, 0.80f, 1.00f), new Color(0.55f, 1.00f, 0.55f), new Color(1.00f, 0.45f, 0.70f),
            new Color(1.00f, 0.90f, 0.40f), new Color(0.70f, 0.60f, 1.00f), new Color(0.40f, 1.00f, 0.90f), new Color(1.00f, 0.70f, 0.55f),
        };

        /// <summary>Builds the globe, its stand and pin under <paramref name="parent"/> at <see cref="DeskLayout.GlobeCentre"/>.
        /// <paramref name="rig"/> may be null (no hand interaction).</summary>
        public static Globe Create(Transform parent, Rig rig)
        {
            var go = new GameObject("Globe");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = DeskLayout.GlobeCentre;
            var globe = go.AddComponent<Globe>();
            globe.Build(rig);
            return globe;
        }

        /// <summary>Puts (lat, lon east+) on top. Longitude is normalised to (-180, 180].</summary>
        public void SetPosition(double latDeg, double lonDeg)
        {
            if (double.IsNaN(latDeg) || double.IsNaN(lonDeg)) return;
            m_Lat = Math.Max(-90.0, Math.Min(90.0, latDeg));
            m_Lon = Angles.Norm180(lonDeg);
            if (m_Lon == -180.0) m_Lon = 180.0;
            m_M = GlobeOrientation.EarthToHorizon(m_Lat, m_Lon);
        }

        /// <summary>Sun GP for the night side and terminator.</summary>
        public void SetSun(double gpLatDeg, double gpLonDeg)
        {
            m_SunEarth = EqualAltitudeCircle.ToVector(gpLatDeg, gpLonDeg);
            m_SunOn = true;
        }

        /// <summary>Removes the night side.</summary>
        public void ClearSun() => m_SunOn = false;

        /// <summary>Replaces the GP dots. Allocates; use <see cref="MoveDots"/> to move the same dots every frame.</summary>
        public void SetDots(IReadOnlyList<GlobeDot> dots)
        {
            int n = dots?.Count ?? 0;
            m_Dots = new GlobeDot[n];
            m_DotEarth = new Vec3d[n];
            m_DotVerts = new Vector3[n * 4];
            var uv0 = new List<Vector4>(n * 4);
            var uv1 = new List<Vector2>(n * 4);
            var tris = new int[n * 6];
            for (int i = 0; i < n; i++)
            {
                var d = dots[i];
                m_Dots[i] = d;
                m_DotEarth[i] = EqualAltitudeCircle.ToVector(d.LatDeg, d.LonDeg);
                var e = ToVector3(m_DotEarth[i]);
                DotStyle(d, out float radius, out float bright);
                for (int c = 0; c < 4; c++)
                {
                    m_DotVerts[4 * i + c] = e;
                    uv0.Add(new Vector4(c == 0 || c == 3 ? -1 : 1, c < 2 ? -1 : 1, (int)d.Kind, i));
                    uv1.Add(new Vector2(radius, bright));
                }
                tris[6 * i] = 4 * i; tris[6 * i + 1] = 4 * i + 2; tris[6 * i + 2] = 4 * i + 1;
                tris[6 * i + 3] = 4 * i; tris[6 * i + 4] = 4 * i + 3; tris[6 * i + 5] = 4 * i + 2;
            }
            m_DotMesh.Clear();
            m_DotMesh.SetVertices(m_DotVerts);
            m_DotMesh.SetUVs(0, uv0);
            m_DotMesh.SetUVs(1, uv1);
            m_DotMesh.SetTriangles(tris, 0, false);
            m_DotMesh.bounds = new Bounds(Vector3.zero, Vector3.one * 2.2f);
            m_HoverIndex = -1;
            m_HoverAmount = 0;
            if (m_HoverKey != -1) { m_HoverKey = -1; DotHovered?.Invoke(-1); }
        }

        /// <summary>Moves the dots given to <see cref="SetDots"/> (same count and order; only LatDeg and LonDeg are read).
        /// Allocation-free, for a time scrub that moves every GP each frame.</summary>
        public void MoveDots(IReadOnlyList<GlobeDot> dots)
        {
            int n = Math.Min(dots?.Count ?? 0, m_Dots.Length);
            for (int i = 0; i < n; i++)
            {
                m_Dots[i].LatDeg = dots[i].LatDeg;
                m_Dots[i].LonDeg = dots[i].LonDeg;
                m_DotEarth[i] = EqualAltitudeCircle.ToVector(dots[i].LatDeg, dots[i].LonDeg);
                var e = ToVector3(m_DotEarth[i]);
                m_DotVerts[4 * i] = e; m_DotVerts[4 * i + 1] = e; m_DotVerts[4 * i + 2] = e; m_DotVerts[4 * i + 3] = e;
            }
            m_DotMesh.SetVertices(m_DotVerts, 0, m_DotVerts.Length,
                UnityEngine.Rendering.MeshUpdateFlags.DontRecalculateBounds | UnityEngine.Rendering.MeshUpdateFlags.DontValidateIndices);
        }

        /// <summary>Replaces the circles of equal altitude (at most <see cref="MaxCircles"/>; extra ones are ignored).
        /// Allocation-free.</summary>
        public void SetCircles(IReadOnlyList<GlobeCircle> circles)
        {
            m_CircleCount = Math.Min(circles?.Count ?? 0, MaxCircles);
            for (int i = 0; i < m_CircleCount; i++)
            {
                m_Circles[i] = circles[i];
                m_CircleEarth[i] = EqualAltitudeCircle.ToVector(circles[i].GpLatDeg, circles[i].GpLonDeg);
            }
        }

        /// <summary>Shows the ghost circle (lighter, breathing in brightness). Allocation-free; may be called every frame.</summary>
        public void SetGhostCircle(in GlobeCircle c)
        {
            m_Ghost = c;
            m_CircleEarth[MaxCircles] = EqualAltitudeCircle.ToVector(c.GpLatDeg, c.GpLonDeg);
            m_GhostOn = true;
        }

        public void ClearGhostCircle() => m_GhostOn = false;

        /// <summary>Eases the zoom back to 1 (the true globe).</summary>
        public void ZoomHome() => m_ZoomHoming = true;

        /// <summary>World position of a dot on the glass, or false when the key is unknown or the dot lies beyond the
        /// zoom lens.</summary>
        public bool TryGetDotPosition(int key, out Vector3 world)
        {
            int i = IndexOfKey(key);
            if (i >= 0 && DotLocal(i, out var local)) { world = m_True.TransformPoint(local); return true; }
            world = default;
            return false;
        }

        /// <summary>World position on the glass that shows the earth point (lat, lon) at the current position and zoom, or
        /// false when it lies beyond the zoom lens.</summary>
        public bool TryGetSurfacePosition(double latDeg, double lonDeg, out Vector3 world)
        {
            var h = m_M.Mul(EqualAltitudeCircle.ToVector(latDeg, lonDeg));
            if (GlobeOrientation.MapToSurface(h, m_Zoom, out var s)) { world = m_True.TransformPoint(ToVector3(s) * Radius); return true; }
            world = default;
            return false;
        }

        void Build(Rig rig)
        {
            m_Rig = rig;
            var trueGo = new GameObject("True Frame");
            trueGo.transform.SetParent(transform, false);
            m_True = trueGo.transform;
            var stand = new GameObject("Stand");
            stand.transform.SetParent(transform, false);

            var brass = MetalMaterial(new Color(0.86f, 0.64f, 0.34f), 1f, 0.26f, 0f);
            var enamel = MetalMaterial(new Color(0.010f, 0.018f, 0.026f), 0f, 0.30f, 1f);
            var ringMat = MetalMaterial(new Color(0.86f, 0.64f, 0.34f), 1f, 0.30f, 0f);
            ringMat.SetFloat("_Ticks", 1f);
            ringMat.SetFloat("_TickInner", GlobeStand.RingInner + 0.005f);
            ringMat.SetFloat("_TickOuter", GlobeStand.RingOuter - 0.0016f);
            var pennant = MetalMaterial(new Color(0.40f, 0.025f, 0.02f), 0f, 0.28f, 1f);
            m_Font = Resources.Load<TMP_FontAsset>("Fonts & Materials/LiberationSans SDF");
            GlobeStand.Build(stand.transform, m_True, brass, enamel, ringMat, pennant, m_Font);

            var shell = GlobeMeshes.Shell(Radius);
            m_GlassBack = NewMaterial("Desk/GlobeGlass", 2990);
            m_GlassBack.SetFloat("_Side", -1f);
            m_GlassBack.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Front);
            m_GlassFront = NewMaterial("Desk/GlobeGlass", 2991);
            m_GlassFront.SetFloat("_Side", 1f);
            m_GlassFront.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Back);
            AddRenderer("Glass (far wall)", shell, m_GlassBack);
            AddRenderer("Glass (near wall)", shell, m_GlassFront);

            m_Lines = NewMaterial("Desk/GlobeLines", 2992);
            m_CoastFilter = AddRenderer("Coastlines", null, m_Lines);
            m_CoastMedium = GlobeCoast.Build(Coastlines.Load(CoastDetail.Medium), "Coast (medium)");
            m_CoastFilter.sharedMesh = m_CoastMedium;
            m_FineRadius = -1;

            // Baked land mask: a faint frost over the land on the glass, so continents read as land.
            try { Shader.SetGlobalTexture(s_LandMask, Coastlines.LoadLandMask()); m_LandBound = true; }
            catch (Exception e) { Debug.LogWarning("Globe: no land mask (" + e.Message + ")."); }

            m_DotMat = NewMaterial("Desk/GlobeDots", 2993);
            m_DotMesh = new Mesh { name = "GP Dots" };
            m_DotMesh.MarkDynamic();
            m_DotFilter = AddRenderer("GP Dots", m_DotMesh, m_DotMat);

            m_HighlightLabel = new Label(m_True, m_Font, "Label (highlight)");
            m_HoverLabel = new Label(m_True, m_Font, "Label (hover)");

            if (rig != null)
            {
                m_LeftGrip = GripAction("Left");
                m_RightGrip = GripAction("Right");
            }

            Shader.SetGlobalVectorArray(s_Circles, m_CircleData);
            Shader.SetGlobalVectorArray(s_CircleColors, m_CircleColors);
            ApplyAllHooks();
            DebugHooks.Changed += OnHookChanged;
            PushShaderState();
        }

        static InputAction GripAction(string hand)
        {
            var a = new InputAction("Globe " + hand + " Grip", InputActionType.Button);
            a.AddBinding($"<XRController>{{{hand}Hand}}/{{GripButton}}");
            a.AddBinding($"<XRHandDevice>{{{hand}Hand}}/graspFirm");
            a.AddBinding($"<HandInteraction>{{{hand}Hand}}/graspFirm");
            a.Enable();
            return a;
        }

        void OnDestroy()
        {
            DebugHooks.Changed -= OnHookChanged;
            m_LeftGrip?.Dispose();
            m_RightGrip?.Dispose();
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (m_Rig != null)
            {
                UpdateHold();
                UpdateHover(dt);
            }
            if (m_ZoomHoming)
            {
                m_Zoom = Mathf.Exp(Mathf.Log(m_Zoom) * Mathf.Exp(-dt * 7f));
                if (m_Zoom < 1.001f) { m_Zoom = 1f; m_ZoomHoming = false; }
            }
        }

        void LateUpdate()
        {
            // The glass, pin and horizon ring are true: they keep world (horizon frame) axes whatever the boat's heading.
            if (m_True.rotation != Quaternion.identity) m_True.rotation = Quaternion.identity;
            UpdateCoastDetail();
            PushShaderState();
            UpdateLabels();
        }

        // Zoomed in, the coast is drawn from the fine (1:10m) set, culled to the part of the earth the lens shows; the
        // cap is rebuilt only when the view has moved or zoomed well beyond it.
        const float FineZoom = 6f;

        void UpdateCoastDetail()
        {
            if (m_Zoom < FineZoom || m_CoastMedium == null)
            {
                if (m_CoastFilter.sharedMesh != m_CoastMedium) m_CoastFilter.sharedMesh = m_CoastMedium;
                return;
            }
            if (!m_FineLoaded) { m_FineSet = Coastlines.Load(CoastDetail.Fine); m_FineLoaded = true; }
            if (m_FineSet == null) return;
            double shown = 180.0 / m_Zoom;
            var here = EqualAltitudeCircle.ToVector(m_Lat, m_Lon);
            double moved = m_FineRadius > 0 ? Angles.Acosd(Vec3d.Dot(here, EqualAltitudeCircle.ToVector(m_FineLat, m_FineLon))) : double.MaxValue;
            if (shown + moved > m_FineRadius || shown < m_FineRadius * 0.35)
            {
                m_FineLat = m_Lat; m_FineLon = m_Lon; m_FineRadius = Math.Min(180.0, shown * 1.6 + 0.5);
                if (m_CoastFine != null) Destroy(m_CoastFine);
                m_CoastFine = GlobeCoast.Build(m_FineSet, "Coast (fine, cap)", m_FineLat, m_FineLon, m_FineRadius);
            }
            if (m_CoastFilter.sharedMesh != m_CoastFine) m_CoastFilter.sharedMesh = m_CoastFine;
        }

        // ---------------------------------------------------------------- hands

        void UpdateHold()
        {
            bool left = m_Rig.LeftHand.gameObject.activeInHierarchy && m_LeftGrip.IsPressed();
            bool right = m_Rig.RightHand.gameObject.activeInHierarchy && m_RightGrip.IsPressed();
            if (left && !m_PrevLeft && NearGlass(m_Rig.LeftHand.position)) m_HoldLeft = true;
            if (right && !m_PrevRight && NearGlass(m_Rig.RightHand.position)) m_HoldRight = true;
            if (!left) m_HoldLeft = false;
            if (!right) m_HoldRight = false;
            m_PrevLeft = left;
            m_PrevRight = right;

            var mode = m_HoldLeft && m_HoldRight ? Mode.Zoom : (m_HoldLeft || m_HoldRight) ? Mode.Roll : Mode.None;
            var rollHand = m_HoldRight ? m_Rig.RightHand : m_Rig.LeftHand;
            if (mode != m_Mode || (mode == Mode.Roll && rollHand != m_RollHand))
            {
                m_Mode = mode;
                if (mode == Mode.Roll) { m_RollHand = rollHand; m_GrabEarth = m_M.Transposed.Mul(MapDirectionOf(rollHand.position)); }
                if (mode == Mode.Zoom)
                {
                    m_ZoomDist0 = Mathf.Max(0.02f, Vector3.Distance(m_Rig.LeftHand.position, m_Rig.RightHand.position));
                    m_Zoom0 = m_Zoom;
                    m_ZoomHoming = false;
                }
            }

            if (m_Mode == Mode.Roll)
            {
                GlobeOrientation.SolveRoll(m_GrabEarth, MapDirectionOf(m_RollHand.position), m_Lat, m_Lon, out double lat, out double lon);
                if (Math.Abs(lat - m_Lat) > 1e-9 || Math.Abs(Angles.Norm180(lon - m_Lon)) > 1e-9)
                {
                    if (ApplyOwnDrag) SetPosition(lat, lon);
                    PositionDragged?.Invoke(lat, lon);
                }
            }
            else if (m_Mode == Mode.Zoom)
            {
                float d = Vector3.Distance(m_Rig.LeftHand.position, m_Rig.RightHand.position);
                m_Zoom = Mathf.Clamp(m_Zoom0 * Mathf.Pow(Mathf.Max(d, 0.01f) / m_ZoomDist0, 2.5f), 1f, MaxZoom);
            }
        }

        /// <summary>True when a grip at this world point would take hold of the glass.</summary>
        public bool InReach(Vector3 world) => NearGlass(world);

        bool NearGlass(Vector3 world)
        {
            float d = m_True.InverseTransformPoint(world).magnitude;
            return d > Radius - 0.05f && d < Radius + GrabReach;
        }

        // Horizon-frame map direction (behind the zoom lens) under a world point.
        Vec3d MapDirectionOf(Vector3 world)
        {
            var l = m_True.InverseTransformPoint(world);
            if (l.sqrMagnitude < 1e-10f) l = Vector3.up;
            var s = new Vec3d(l.x, l.y, l.z).Normalized;
            return GlobeOrientation.SurfaceToMap(s, m_Zoom);
        }

        Vector3 TipOf(Transform hand) => hand.position + hand.forward * TipOffset;

        void UpdateHover(float dt)
        {
            int best = -1;
            float bestDist = float.MaxValue;
            if (m_Mode == Mode.None)
            {
                for (int h = 0; h < 2; h++)
                {
                    var hand = h == 0 ? m_Rig.LeftHand : m_Rig.RightHand;
                    if (!hand.gameObject.activeInHierarchy) continue;
                    var tip = m_True.InverseTransformPoint(TipOf(hand));
                    if (Mathf.Abs(tip.magnitude - Radius) > HoverRadius) continue;
                    for (int i = 0; i < m_Dots.Length; i++)
                    {
                        if (!DotLocal(i, out var p)) continue;
                        float d = Vector3.Distance(tip, p);
                        if (d < bestDist) { bestDist = d; best = i; }
                    }
                }
            }
            if (bestDist > HoverRadius) best = -1;
            if (best < 0 && m_ForcedHoverKey != -1) { best = IndexOfKey(m_ForcedHoverKey); bestDist = HoverRadius; }

            if (best != m_HoverIndex && best >= 0) m_HoverIndex = best;
            int key = best >= 0 ? m_Dots[best].Key : -1;
            if (key != m_HoverKey)
            {
                m_HoverKey = key;
                DotHovered?.Invoke(key);
            }
            m_HoverAmount = Mathf.MoveTowards(m_HoverAmount, best >= 0 ? 1f : 0f, dt / 0.15f);
            if (m_HoverAmount <= 0f) m_HoverIndex = -1;

            if (best >= 0 && bestDist <= TouchRadius)
            {
                if (m_TouchKey != key)
                {
                    m_TouchKey = key;
                    if (HighlightOnTouch) m_HighlightKey = key;
                    DotTouched?.Invoke(key);
                }
            }
            else if (best < 0 || bestDist > TouchRadius * 1.8f) m_TouchKey = -1;
        }

        // ---------------------------------------------------------------- dots and labels

        static void DotStyle(in GlobeDot d, out float radius, out float bright)
        {
            float k = Mathf.Clamp(2.5f - d.Magnitude, 0f, 4f);
            switch (d.Kind)
            {
                case GlobeDotKind.Sun: radius = 0.0034f; bright = 1.3f; break;
                case GlobeDotKind.Moon: radius = 0.0030f; bright = 1.1f; break;
                case GlobeDotKind.Planet: radius = 0.0011f + 0.00008f * k; bright = 0.85f + 0.08f * k; break;
                default: radius = 0.00055f + 0.00017f * k; bright = 0.42f + 0.2f * k; break;
            }
        }

        bool DotLocal(int i, out Vector3 local)
        {
            var h = m_M.Mul(m_DotEarth[i]);
            if (GlobeOrientation.MapToSurface(h, m_Zoom, out var s)) { local = ToVector3(s) * (Radius + 0.0004f); return true; }
            local = default;
            return false;
        }

        int IndexOfKey(int key)
        {
            if (key == -1) return -1;
            for (int i = 0; i < m_Dots.Length; i++) if (m_Dots[i].Key == key) return i;
            return -1;
        }

        void UpdateLabels()
        {
            int hl = IndexOfKey(m_HighlightKey);
            var head = m_Rig != null ? m_Rig.Head : (Camera.main != null ? Camera.main.transform : null);
            PlaceLabel(m_HighlightLabel, hl, hl >= 0 ? 1f : 0f, head);
            int hv = m_HoverIndex >= 0 && m_HoverIndex != hl ? m_HoverIndex : -1;
            PlaceLabel(m_HoverLabel, hv, hv >= 0 ? m_HoverAmount : 0f, head);
        }

        void PlaceLabel(Label label, int index, float alpha, Transform head)
        {
            if (index < 0 || alpha <= 0.001f || head == null || !DotLocal(index, out var local))
            {
                label.Hide();
                return;
            }
            var dot = m_True.TransformPoint(local);
            var normal = m_True.TransformDirection(local.normalized);
            DotStyle(m_Dots[index], out float radius, out _);
            var toLabel = (dot - head.position).normalized;
            var rot = Quaternion.LookRotation(toLabel, Vector3.up);
            var right = rot * Vector3.right;
            // Beside the dot, just off the glass, on the side away from the highlight ring.
            var pos = dot + normal * 0.003f + right * (radius * 2.6f + 0.0025f);
            label.Show(m_Dots[index].Name, pos, rot, alpha);
        }

        sealed class Label
        {
            readonly TextMeshPro m_Text;
            string m_Shown;
            float m_Alpha = -1;

            public Label(Transform parent, TMP_FontAsset font, string name)
            {
                var go = new GameObject(name);
                go.transform.SetParent(parent, false);
                m_Text = go.AddComponent<TextMeshPro>();
                if (font != null) m_Text.font = font;
                m_Text.fontSize = 0.095f;                     // TMP 3D: 0.1 m per point; cap height about 6.5 mm
                m_Text.alignment = TextAlignmentOptions.Left;
                m_Text.textWrappingMode = TextWrappingModes.NoWrap;
                m_Text.overflowMode = TextOverflowModes.Overflow;
                m_Text.rectTransform.pivot = new Vector2(0f, 0.5f);
                m_Text.rectTransform.sizeDelta = new Vector2(0.2f, 0.01f);
                m_Text.color = new Color(1.0f, 0.95f, 0.86f, 1f);
                m_Text.outlineWidth = 0.22f;
                m_Text.outlineColor = new Color32(10, 12, 16, 255);
                m_Text.renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                go.SetActive(false);
            }

            public void Show(string text, Vector3 position, Quaternion rotation, float alpha)
            {
                if (!m_Text.gameObject.activeSelf) m_Text.gameObject.SetActive(true);
                if (!ReferenceEquals(text, m_Shown)) { m_Text.text = text ?? ""; m_Shown = text; }
                if (Mathf.Abs(alpha - m_Alpha) > 0.01f) { m_Text.alpha = alpha; m_Alpha = alpha; }
                m_Text.transform.SetPositionAndRotation(position, rotation);
            }

            public void Hide()
            {
                if (m_Text.gameObject.activeSelf) m_Text.gameObject.SetActive(false);
            }
        }

        // ---------------------------------------------------------------- shader state

        void PushShaderState()
        {
            var mt = m_M.Transposed;
            Shader.SetGlobalMatrix(s_H2E, ToMatrix(mt));
            Shader.SetGlobalMatrix(s_E2H, ToMatrix(m_M));
            Shader.SetGlobalVector(s_Lens, new Vector4(m_Zoom, 1f / m_Zoom, Radius, Time.timeSinceLevelLoad));
            Shader.SetGlobalVector(s_Sun, m_SunOn ? (Vector4)ToVector3(m_M.Mul(m_SunEarth)) + new Vector4(0, 0, 0, 1) : Vector4.zero);
            Shader.SetGlobalVector(s_Grid, GridSteps(m_Zoom));
            for (int i = 0; i < m_CircleCount; i++)
            {
                var c = m_M.Mul(m_CircleEarth[i]);
                m_CircleData[i] = new Vector4((float)c.X, (float)c.Y, (float)c.Z, (float)(m_Circles[i].RadiusDeg * Angles.DegToRad));
                var col = m_Circles[i].Color;
                m_CircleColors[i] = new Vector4(col.r, col.g, col.b, Mathf.Clamp01(m_Circles[i].Strength));
            }
            if (m_GhostOn)
            {
                var c = m_M.Mul(m_CircleEarth[MaxCircles]);
                m_CircleData[MaxCircles] = new Vector4((float)c.X, (float)c.Y, (float)c.Z, (float)(m_Ghost.RadiusDeg * Angles.DegToRad));
                m_CircleColors[MaxCircles] = new Vector4(m_Ghost.Color.r, m_Ghost.Color.g, m_Ghost.Color.b, Mathf.Clamp01(m_Ghost.Strength));
            }
            Shader.SetGlobalVectorArray(s_Circles, m_CircleData);
            Shader.SetGlobalVectorArray(s_CircleColors, m_CircleColors);
            Shader.SetGlobalVector(s_CircleInfo, new Vector4(m_CircleCount, m_GhostOn ? 1 : 0, m_GhostOn ? Mathf.Clamp01(m_Ghost.Strength) : 0, 0));
            Shader.SetGlobalVector(s_Land, m_LandBound ? new Vector4(1f, 0f, 0f, 0f) : Vector4.zero);
            Shader.SetGlobalVector(s_DotState, new Vector4(IndexOfKey(m_HighlightKey), m_HoverIndex, m_HoverAmount, 0));
        }

        static readonly double[] s_NiceStepsDeg = { 30, 15, 10, 5, 2, 1, 0.5, 1.0 / 6, 1.0 / 12, 1.0 / 30, 1.0 / 60 };

        /// <summary>Graticule steps for a zoom: the major step keeps lines about 15° of glass apart, and the next finer
        /// step fades in as the zoom approaches the point where it becomes the major one.</summary>
        static Vector4 GridSteps(float zoom)
        {
            double target = 15.0 / zoom;
            int k = 0;
            while (k + 1 < s_NiceStepsDeg.Length && s_NiceStepsDeg[k + 1] >= target - 1e-9) k++;
            double major = s_NiceStepsDeg[k];
            double minor = k + 1 < s_NiceStepsDeg.Length ? s_NiceStepsDeg[k + 1] : major;
            float alpha = minor < major ? Mathf.Clamp01((float)((major / target - 1.0) / (major / minor - 1.0))) : 0f;
            int dashes = Mathf.Max(36, Mathf.RoundToInt(180f * zoom));
            return new Vector4((float)(major * Angles.DegToRad), (float)(minor * Angles.DegToRad), alpha, 2f * Mathf.PI / dashes);
        }

        // ---------------------------------------------------------------- debug hooks

        void ApplyAllHooks()
        {
            SetPosition(DebugHooks.LatitudeDeg ?? 40.0, DebugHooks.LongitudeDeg ?? -40.0);
            foreach (var key in new[] { KeyZoom, KeyDemo, KeySun, KeyCircles, KeyGhost, KeySights, KeyHighlight, KeyHover })
                if (DebugHooks.TryGet(key, out var value)) OnHookChanged(key, value);
        }

        void OnHookChanged(string key, string value)
        {
            if (this == null) return;
            var k = key.ToLowerInvariant();
            try
            {
                switch (k)
                {
                    case DebugHooks.KeyLatitude:
                    case DebugHooks.KeyLongitude:
                        SetPosition(DebugHooks.LatitudeDeg ?? 40.0, DebugHooks.LongitudeDeg ?? -40.0);
                        if (DebugHooks.TryGet(KeySights, out var s)) OnHookChanged(KeySights, s);
                        if (DebugHooks.TryGet(KeyGhost, out var g)) OnHookChanged(KeyGhost, g);
                        break;
                    case DebugHooks.KeyUtc:
                        if (DebugHooks.GetBool(KeyDemo)) ApplyDemo();
                        if (DebugHooks.TryGet(KeySights, out var s2)) OnHookChanged(KeySights, s2);
                        break;
                    case KeyZoom: Zoom = (float)DebugHooks.GetDouble(KeyZoom, 1.0); break;
                    case KeyDemo:
                        if (DebugHooks.GetBool(KeyDemo)) ApplyDemo();
                        else { SetDots(null); ClearSun(); }
                        break;
                    case KeySun:
                        var sun = ParseNumbers(value);
                        if (sun != null && sun.Count >= 2) SetSun(sun[0], sun[1]); else ClearSun();
                        break;
                    case KeyCircles:
                    {
                        var list = new List<GlobeCircle>();
                        if (!string.IsNullOrEmpty(value))
                            foreach (var item in value.Split('|'))
                            {
                                var n = ParseNumbers(item);
                                if (n != null && n.Count >= 3) list.Add(new GlobeCircle(n[0], n[1], n[2], s_Palette[list.Count % s_Palette.Length]));
                            }
                        SetCircles(list);
                        break;
                    }
                    case KeyGhost:
                    {
                        var parts = string.IsNullOrEmpty(value) ? Array.Empty<string>() : value.Split('/');
                        if (parts.Length == 2 && !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                        {
                            // Name/offset: that body's circle through the current position, radius offset by offset degrees.
                            var c = SightCircle(parts[0], Color.white);
                            c.RadiusDeg += double.Parse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture);
                            SetGhostCircle(new GlobeCircle(c.GpLatDeg, c.GpLonDeg, c.RadiusDeg, GhostColor, 1f));
                            break;
                        }
                        var n = ParseNumbers(value);
                        if (n != null && n.Count >= 3) SetGhostCircle(new GlobeCircle(n[0], n[1], n[2], GhostColor, 1f));
                        else ClearGhostCircle();
                        break;
                    }
                    case KeySights: ApplySights(value); break;
                    case KeyHighlight: Highlight = string.IsNullOrEmpty(value) ? -1 : int.Parse(value, CultureInfo.InvariantCulture); break;
                    case KeyHover: m_ForcedHoverKey = string.IsNullOrEmpty(value) ? -1 : int.Parse(value, CultureInfo.InvariantCulture); break;
                }
            }
            catch (FormatException ex)
            {
                Debug.LogWarning($"Globe: debug key {key}='{value}' not understood ({ex.Message}).");
            }
        }

        static List<double> ParseNumbers(string item)
        {
            if (string.IsNullOrEmpty(item)) return null;
            var parts = item.Split('/');
            var list = new List<double>(parts.Length);
            foreach (var p in parts) list.Add(double.Parse(p, NumberStyles.Float, CultureInfo.InvariantCulture));
            return list;
        }

        static double DemoUt() => UtTime.FromDateTime(DebugHooks.UtcOverride ?? DemoUtc);

        /// <summary>globe.demo: the 58 navigational stars and the six bodies at the hook time, from Core.</summary>
        void ApplyDemo()
        {
            double ut = DemoUt();
            double aries = Almanac.GhaAries(ut);
            var epoch = StarEpoch.At(ut);
            var dots = new List<GlobeDot>(NavStars.Count + 6);
            for (int i = 0; i < NavStars.Count; i++)
            {
                Almanac.Star(i, in epoch, out double sha, out double dec);
                EqualAltitudeCircle.GeographicalPosition(Angles.Norm360(aries + sha), dec, out double lat, out double lon);
                dots.Add(new GlobeDot(i, NavStars.Names[i], lat, lon, (float)NavStars.All[i].Vmag, GlobeDotKind.Star));
            }
            foreach (NavBody body in Enum.GetValues(typeof(NavBody)))
            {
                var b = Almanac.Body(body, ut);
                EqualAltitudeCircle.GeographicalPosition(b.Gha, b.Dec, out double lat, out double lon);
                var kind = body == NavBody.Sun ? GlobeDotKind.Sun : body == NavBody.Moon ? GlobeDotKind.Moon : GlobeDotKind.Planet;
                dots.Add(new GlobeDot(BodyKeyBase + (int)body, body.ToString(), lat, lon, (float)b.Magnitude, kind));
                if (body == NavBody.Sun) SetSun(lat, lon);
            }
            SetDots(dots);
        }

        /// <summary>globe.sights=Name/Name/...: circles of equal altitude of those stars or bodies through the current
        /// position at the hook time (radius 90° − Hc from Core's sight reduction).</summary>
        void ApplySights(string value)
        {
            var list = new List<GlobeCircle>();
            if (!string.IsNullOrEmpty(value))
            {
                foreach (var name in value.Split('/'))
                    list.Add(SightCircle(name, s_Palette[list.Count % s_Palette.Length]));
            }
            SetCircles(list);
        }

        public static readonly Color GhostColor = new Color(0.85f, 0.95f, 1f);

        // The circle of equal altitude of a navigational star or body through the current position at the hook time.
        GlobeCircle SightCircle(string name, Color color)
        {
            double ut = DemoUt();
            double gha, dec;
            int star = NavStars.IndexOf(name);
            if (star >= 0)
            {
                Almanac.Star(star, ut, out double sha, out dec);
                gha = Angles.Norm360(Almanac.GhaAries(ut) + sha);
            }
            else if (Enum.TryParse(name, true, out NavBody body))
            {
                var b = Almanac.Body(body, ut);
                gha = b.Gha; dec = b.Dec;
            }
            else throw new FormatException($"no navigational star or body named '{name}'");
            SightReduction.HcZn(m_Lat, dec, SightReduction.Lha(gha, m_Lon), out double hc, out _);
            EqualAltitudeCircle.GeographicalPosition(gha, dec, out double lat, out double lon);
            return new GlobeCircle(lat, lon, EqualAltitudeCircle.RadiusDeg(hc), color);
        }

        // ---------------------------------------------------------------- helpers

        Material NewMaterial(string shaderPath, int queue)
        {
            var shader = Resources.Load<Shader>(shaderPath);
            if (shader == null) throw new InvalidOperationException($"Globe: shader Resources/{shaderPath} is missing.");
            return new Material(shader) { renderQueue = queue, name = shaderPath.Substring(shaderPath.LastIndexOf('/') + 1) };
        }

        Material MetalMaterial(Color color, float metallic, float roughness, float clearCoat)
        {
            var m = NewMaterial("Desk/GlobeMetal", 2000);
            m.SetColor("_BaseColor", color);
            m.SetFloat("_Metallic", metallic);
            m.SetFloat("_Roughness", roughness);
            m.SetFloat("_ClearCoat", clearCoat);
            return m;
        }

        MeshFilter AddRenderer(string name, Mesh mesh, Material material)
        {
            var go = new GameObject(name);
            go.transform.SetParent(m_True, false);
            var f = go.AddComponent<MeshFilter>();
            f.sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return f;
        }

        static Vector3 ToVector3(in Vec3d v) => new Vector3((float)v.X, (float)v.Y, (float)v.Z);

        static Matrix4x4 ToMatrix(in Mat3d m)
        {
            var r = Matrix4x4.identity;
            r.m00 = (float)m.M00; r.m01 = (float)m.M01; r.m02 = (float)m.M02;
            r.m10 = (float)m.M10; r.m11 = (float)m.M11; r.m12 = (float)m.M12;
            r.m20 = (float)m.M20; r.m21 = (float)m.M21; r.m22 = (float)m.M22;
            return r;
        }
    }
}
