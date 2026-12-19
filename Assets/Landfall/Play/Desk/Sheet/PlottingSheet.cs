using System;
using System.Collections.Generic;
using System.Globalization;
using Landfall.Common;
using Landfall.Core;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace Landfall.Play
{
    /// <summary>
    /// The paper-space primitive the plot shader receives for one curve, in the float precision it receives it
    /// (see <see cref="SheetCurve"/> for the form). <see cref="Distance"/> and <see cref="InRange"/> are float
    /// ports of the shader's arithmetic, so tests can check what is actually drawn.
    /// </summary>
    public struct SheetPlotCurve
    {
        /// <summary>Nearest point to the sheet centre, unit normal, signed curvature, arc range and circumference, as sent.</summary>
        public float Qx, Qy, Mx, My, K, S0, S1, Circumference;
        /// <summary>True for a whole circle.</summary>
        public bool Full;
        /// <summary>Stroke half width in metres and opacity (0 when faded out).</summary>
        public float HalfWidth, Alpha;

        internal static SheetPlotCurve From(in SheetCurve c, float halfWidth, float alpha) => new SheetPlotCurve
        {
            Qx = (float)c.Qx, Qy = (float)c.Qy, Mx = (float)c.Mx, My = (float)c.My, K = (float)c.K,
            S0 = c.Full ? -1e30f : (float)c.S0, S1 = c.Full ? 1e30f : (float)c.S1,
            Circumference = c.K == 0.0 ? 1e30f : (float)c.Circumference,
            Full = c.Full, HalfWidth = halfWidth, Alpha = alpha,
        };

        /// <summary>The curve as these float numbers define it, in double, for sampling.</summary>
        public SheetCurve ToCurve() => new SheetCurve { Qx = Qx, Qy = Qy, Mx = Mx, My = My, K = K, S0 = S0, S1 = S1, Full = Full };

        /// <summary>Float port of the shader's distance from paper point (x, y) to the curve, metres.</summary>
        public float Distance(float x, float y)
        {
            float wx = x - Qx, wy = y - Qy;
            float wm = wx * Mx + wy * My, w2 = wx * wx + wy * wy;
            return Mathf.Abs(K * w2 - 2f * wm) / (Mathf.Sqrt(Mathf.Max(0f, 1f - 2f * K * wm + K * K * w2)) + 1f);
        }

        /// <summary>Float port of the shader's arc-range test at paper point (x, y).</summary>
        public bool InRange(float x, float y)
        {
            if (Full) return true;
            float wx = x - Qx, wy = y - Qy;
            float wm = wx * Mx + wy * My, wt = -My * wx + Mx * wy;
            float s = Mathf.Abs(K) * Mathf.Sqrt(wx * wx + wy * wy) < 1e-4f ? wt : Mathf.Atan2(K * wt, 1f - K * wm) / K;
            if (s < S0) s += Circumference;
            return s >= S0 && s <= S1;
        }
    }

    /// <summary>What the plot shader draws for one sight.</summary>
    public struct SheetSightPrimitives
    {
        /// <summary>Circle of equal altitude (whole circle).</summary>
        public SheetPlotCurve Circle;
        /// <summary>Azimuth line toward the geographical position.</summary>
        public SheetPlotCurve Azimuth;
        /// <summary>Intercept, from the assumed position to the foot.</summary>
        public SheetPlotCurve Intercept;
        /// <summary>Line of position between Core's end points.</summary>
        public SheetPlotCurve Lop;
    }

    /// <summary>
    /// The plotting sheet on the chart table: heavy chart paper with a stereographic plot centred on a view centre,
    /// zooming continuously from ocean scale (half width about 3000 nautical miles) to ±30 nautical miles. Every circle
    /// on the sphere is drawn exactly at every zoom: circles of equal altitude, meridians and parallels, and the great
    /// circles of azimuth lines, intercepts and lines of position. Inputs are plain numbers; it does no navigation
    /// arithmetic. One-handed grip-drag on the paper pans; gripping with both hands and pulling apart or together zooms.
    /// Debug keys: sheet.zoom (0..1), sheet.demo=1, sheet.centre=lat/lon.
    /// </summary>
    public sealed class PlottingSheet : MonoBehaviour
    {
        /// <summary>Debug key: zoom 0..1.</summary>
        public const string KeyZoom = "sheet.zoom";
        /// <summary>Debug key: demo plot (DR from the lat/lon hooks, default 40° N 40° W; time from utc).</summary>
        public const string KeyDemo = "sheet.demo";
        /// <summary>Debug key: view centre as lat/lon in degrees, e.g. 36.0/-5.6.</summary>
        public const string KeyCentre = "sheet.centre";

        /// <summary>Half width of the map at zoom 0 and 1, nautical miles.</summary>
        public const double OceanHalfWidthNm = 3000.0, FineHalfWidthNm = 30.0;
        /// <summary>Most sights drawn.</summary>
        public const int MaxSights = 6;

        /// <summary>Paper half size, metres.</summary>
        public static readonly Vector2 PaperHalf = new Vector2(DeskLayout.SheetWidth * 0.5f, DeskLayout.SheetDepth * 0.5f);
        /// <summary>Margin for labels outside the scale band, and the band's width, metres.</summary>
        public const float LabelMargin = 0.0150f, Band = 0.0032f;
        /// <summary>Half size of the map inside the neat line, metres.</summary>
        public static Vector2 MapHalf => PaperHalf - new Vector2(LabelMargin + Band, LabelMargin + Band);

        const float PaperLift = 0.0004f, ShadowLift = 0.0001f, InkLift = 0.0006f, PlotLift = 0.0008f, LabelLift = 0.0009f;
        const float MarginLabelCap = 0.0056f, SightLabelCap = 0.0058f, FixLabelCap = 0.0052f;  // legible at the standing eye (about 1 m, oblique)
        const int MaxCurves = 32, MaxMarks = 16;
        const float GrabHeight = 0.15f, GrabSlack = 0.02f;

        static readonly Color Graphite = new Color(0.33f, 0.33f, 0.35f);
        static readonly Color GraphiteDark = new Color(0.22f, 0.22f, 0.24f);
        static readonly Color CoastInk = new Color(0.36f, 0.27f, 0.17f);

        Rig m_Rig;
        Material m_PaperMat, m_InkMat, m_PlotMat, m_ShadowMat;
        Mesh m_InkMesh;
        readonly SheetInkMesh m_Ink = new SheetInkMesh();
        SheetLabels m_Labels;

        double m_CentreLat = 40.0, m_CentreLon = -40.0;
        float m_Zoom;
        bool m_HasDr, m_HasFix;
        double m_DrLat, m_DrLon, m_FixLat, m_FixLon;
        readonly List<SheetSight> m_Sights = new List<SheetSight>();
        readonly List<double> m_Obstacles = new List<double>();   // straight-enough plot segments near the fix: x0, y0, x1, y1
        SheetSightPrimitives[] m_Prims = new SheetSightPrimitives[0];
        bool m_Dirty = true;

        readonly Vector4[] m_CurveA = new Vector4[MaxCurves], m_CurveB = new Vector4[MaxCurves], m_CurveC = new Vector4[MaxCurves], m_CurveD = new Vector4[MaxCurves];
        readonly Vector4[] m_MarkA = new Vector4[MaxMarks], m_MarkB = new Vector4[MaxMarks];
        int m_CurveCount, m_StaticMarks;
        MeshRenderer m_PlotRenderer;
        MaterialPropertyBlock m_PlotBlock;

        // Interaction.
        InputAction m_LeftGrip, m_RightGrip;
        readonly Hand[] m_Hands = { new Hand(), new Hand() };
        int m_GestureHands;
        double m_AnchorLat, m_AnchorLon, m_GestureStartDist;
        float m_GestureStartZoom;

        sealed class Hand
        {
            public bool Over, Gripped, Grabbing;
            public double X, Y;
        }

        /// <summary>Raised when the zoom changes, by any means.</summary>
        public event Action<float> ZoomChanged;

        /// <summary>Builds the sheet at <see cref="DeskLayout.SheetCentre"/> under <paramref name="parent"/>.</summary>
        public static PlottingSheet Create(Transform parent, Rig rig)
        {
            var go = new GameObject("PlottingSheet");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = DeskLayout.SheetCentre;
            var sheet = go.AddComponent<PlottingSheet>();
            sheet.m_Rig = rig;
            sheet.Build();
            sheet.ApplyHooks();
            DebugHooks.Changed += sheet.OnHookChanged;
            return sheet;
        }

        // ---- View ------------------------------------------------------------------------------------------

        /// <summary>Centre of the view, degrees (longitude east-positive).</summary>
        public double CentreLatDeg => m_CentreLat;
        /// <summary>Centre of the view, degrees (longitude east-positive).</summary>
        public double CentreLonDeg => m_CentreLon;

        /// <summary>Moves the view centre.</summary>
        public void SetView(double centreLatDeg, double centreLonDeg)
        {
            m_CentreLat = Math.Max(-89.9, Math.Min(89.9, centreLatDeg));
            m_CentreLon = Angles.Norm180(centreLonDeg);
            m_Dirty = true;
        }

        /// <summary>0 = ocean scale (half width 3000 nm), 1 = ±30 nm; logarithmic in between. Clamped.</summary>
        public float Zoom
        {
            get => m_Zoom;
            set
            {
                float z = Mathf.Clamp01(float.IsNaN(value) ? 0f : value);
                if (z == m_Zoom) return;
                m_Zoom = z;
                m_Dirty = true;
                ZoomChanged?.Invoke(z);
            }
        }

        /// <summary>Distance from the centre to the left or right neat line, nautical miles of great circle.</summary>
        public double HalfWidthNm => OceanHalfWidthNm * Math.Pow(FineHalfWidthNm / OceanHalfWidthNm, m_Zoom);

        /// <summary>The current projection.</summary>
        public SheetProjection.View View =>
            new SheetProjection.View(m_CentreLat, m_CentreLon, SheetProjection.MetresPerRadianFor(HalfWidthNm, MapHalf.x));

        /// <summary>Returns the view centre to the DR.</summary>
        public void Recentre()
        {
            if (m_HasDr) SetView(m_DrLat, m_DrLon);
        }

        /// <summary>Latitude and longitude of a paper position (metres from the sheet centre, x east, y north).</summary>
        public void PaperToLatLon(double x, double y, out double latDeg, out double lonDeg) =>
            SheetProjection.Inverse(View, x, y, out latDeg, out lonDeg);

        /// <summary>As <see cref="PaperToLatLon(double, double, out double, out double)"/>.</summary>
        public void PaperToLatLon(Vector2 paperMetres, out double latDeg, out double lonDeg) =>
            PaperToLatLon(paperMetres.x, paperMetres.y, out latDeg, out lonDeg);

        /// <summary>Paper position of a latitude/longitude; false at the antipode of the centre.</summary>
        public bool LatLonToPaper(double latDeg, double lonDeg, out double x, out double y) =>
            SheetProjection.Forward(View, latDeg, lonDeg, out x, out y);

        // ---- Plot content ----------------------------------------------------------------------------------

        /// <summary>Dead-reckoning position.</summary>
        public void SetDr(double latDeg, double lonDeg)
        {
            m_HasDr = true; m_DrLat = latDeg; m_DrLon = lonDeg; m_Dirty = true;
        }

        /// <summary>True once a DR has been set.</summary>
        public bool HasDr => m_HasDr;

        /// <summary>Replaces the sights (at most <see cref="MaxSights"/> are drawn).</summary>
        public void SetSights(IReadOnlyList<SheetSight> sights)
        {
            m_Sights.Clear();
            if (sights != null) for (int i = 0; i < sights.Count && i < MaxSights; i++) m_Sights.Add(sights[i]);
            m_Dirty = true;
        }

        /// <summary>Sights being drawn.</summary>
        public int SightCount => m_Sights.Count;

        /// <summary>Shows the fix and its coordinates.</summary>
        public void SetFix(double latDeg, double lonDeg)
        {
            m_HasFix = true; m_FixLat = latDeg; m_FixLon = lonDeg; m_Dirty = true;
        }

        /// <summary>Hides the fix.</summary>
        public void ClearFix()
        {
            m_HasFix = false; m_Dirty = true;
        }

        /// <summary>The primitives the shader is drawing for sight i, as of the last rebuild (forces one if needed).</summary>
        public SheetSightPrimitives GetSightPrimitives(int i)
        {
            if (m_Dirty) Rebuild();
            return m_Prims[i];
        }

        /// <summary>Texts of the labels currently shown (for tests and debugging).</summary>
        public List<string> VisibleLabels()
        {
            if (m_Dirty) Rebuild();
            var list = new List<string>();
            foreach (var t in m_Labels.Visible) list.Add(t.text);
            return list;
        }

        // ---- Build -----------------------------------------------------------------------------------------

        void Build()
        {
            m_PaperMat = LoadMaterial("Desk/SheetPaper");
            m_InkMat = LoadMaterial("Desk/SheetInk");
            m_PlotMat = LoadMaterial("Desk/SheetPlot");
            m_ShadowMat = LoadMaterial("Desk/SheetShadow");
            Vector2 map = MapHalf;
            var mapV = new Vector4(map.x, map.y, 0, 0);
            var paperV = new Vector4(PaperHalf.x, PaperHalf.y, 0, 0);
            if (m_PaperMat != null) { m_PaperMat.SetVector("_PaperHalf", paperV); m_PaperMat.SetVector("_MapHalf", mapV); m_PaperMat.SetFloat("_Band", Band); }
            if (m_ShadowMat != null) m_ShadowMat.SetVector("_PaperHalf", paperV);
            if (m_InkMat != null) m_InkMat.SetVector("_MapHalf", mapV);
            if (m_PlotMat != null) m_PlotMat.SetVector("_MapHalf", mapV);

            AddQuad("Shadow", PaperHalf + new Vector2(0.012f, 0.012f), ShadowLift, m_ShadowMat);
            AddQuad("Paper", PaperHalf, PaperLift, m_PaperMat);
            m_InkMesh = new Mesh { name = "SheetInk" };
            m_InkMesh.MarkDynamic();
            AddRenderer("Ink", m_InkMesh, InkLift, m_InkMat);
            m_PlotRenderer = AddQuad("Plot", PaperHalf, PlotLift, m_PlotMat);
            m_Labels = new SheetLabels(transform, LabelLift);

            m_LeftGrip = new InputAction("SheetLeftGrip", InputActionType.Button, "<XRController>{LeftHand}/{GripButton}");
            m_RightGrip = new InputAction("SheetRightGrip", InputActionType.Button, "<XRController>{RightHand}/{GripButton}");
            m_LeftGrip.Enable();
            m_RightGrip.Enable();
        }

        static Material LoadMaterial(string shaderPath)
        {
            var shader = Resources.Load<Shader>(shaderPath);
            if (shader == null)
            {
                Debug.LogError($"PlottingSheet: shader Resources/{shaderPath} not found.");
                return null;
            }
            return new Material(shader) { name = shader.name };
        }

        MeshRenderer AddQuad(string name, Vector2 half, float lift, Material mat)
        {
            var mesh = new Mesh { name = "Sheet" + name };
            mesh.SetVertices(new[]
            {
                new Vector3(-half.x, 0, -half.y), new Vector3(-half.x, 0, half.y),
                new Vector3(half.x, 0, half.y), new Vector3(half.x, 0, -half.y),
            });
            mesh.SetNormals(new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up });
            mesh.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0);
            mesh.RecalculateBounds();
            return AddRenderer(name, mesh, lift, mat);
        }

        MeshRenderer AddRenderer(string name, Mesh mesh, float lift, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0, lift, 0);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return r;
        }

        void OnDestroy()
        {
            DebugHooks.Changed -= OnHookChanged;
            m_LeftGrip?.Dispose();
            m_RightGrip?.Dispose();
            Release(m_InkMesh);
            foreach (var m in new[] { m_PaperMat, m_InkMat, m_PlotMat, m_ShadowMat }) Release(m);
        }

        static void Release(UnityEngine.Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) Destroy(o); else DestroyImmediate(o);
        }

        // ---- Debug hooks -----------------------------------------------------------------------------------

        void OnHookChanged(string key, string value)
        {
            if (key == null) return;
            if (key.StartsWith("sheet.", StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, DebugHooks.KeyLatitude, StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, DebugHooks.KeyLongitude, StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, DebugHooks.KeyUtc, StringComparison.OrdinalIgnoreCase))
                ApplyHooks();
        }

        void ApplyHooks()
        {
            bool demo = DebugHooks.GetBool(KeyDemo);
            if (demo)
            {
                double lat = DebugHooks.LatitudeDeg ?? 40.0, lon = DebugHooks.LongitudeDeg ?? -40.0;
                var r = SheetDemo.Build(lat, lon, DebugHooks.UtcOverride ?? SheetDemo.DefaultUtc);
                SetDr(lat, lon);
                SetSights(r.Sights);
                SetFix(r.Fix.LatDeg, r.Fix.LonDeg);
                SetView(lat, lon);
            }
            if (DebugHooks.TryGet(KeyCentre, out string c) && c != null)
            {
                var parts = c.Split('/');
                if (parts.Length == 2 && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double la)
                                      && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double lo))
                    SetView(la, lo);
            }
            if (DebugHooks.TryGet(KeyZoom, out _)) Zoom = (float)DebugHooks.GetDouble(KeyZoom, m_Zoom);
        }

        // ---- Frame -----------------------------------------------------------------------------------------

        void Update()
        {
            UpdateHands();
        }

        void LateUpdate()
        {
            if (m_Dirty) Rebuild();
            UpdateMarks();
        }

        void UpdateHands()
        {
            if (m_Rig == null) return;
            ReadHand(m_Hands[0], m_Rig.LeftHand, m_LeftGrip);
            ReadHand(m_Hands[1], m_Rig.RightHand, m_RightGrip);
            int grabbing = 0;
            Hand a = null, b = null;
            foreach (var h in m_Hands)
            {
                if (h.Grabbing) { grabbing++; if (a == null) a = h; else b = h; }
            }
            if (grabbing != m_GestureHands)
            {
                m_GestureHands = grabbing;
                if (grabbing > 0) BeginGesture(a, b);
                return;
            }
            if (grabbing == 0) return;
            if (grabbing == 2)
            {
                double d = Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
                if (m_GestureStartDist > 0.01 && d > 0.001)
                    Zoom = (float)(m_GestureStartZoom + Math.Log(d / m_GestureStartDist) / Math.Log(OceanHalfWidthNm / FineHalfWidthNm));
            }
            // Keep the anchored position under the hand (or the midpoint of both hands).
            double px = b == null ? a.X : 0.5 * (a.X + b.X), py = b == null ? a.Y : 0.5 * (a.Y + b.Y);
            for (int it = 0; it < 2; it++)
            {
                var v = View;
                if (!SheetProjection.Forward(v, m_AnchorLat, m_AnchorLon, out double qx, out double qy)) break;
                if (Math.Abs(qx - px) < 1e-7 && Math.Abs(qy - py) < 1e-7) break;
                SheetProjection.Inverse(v, qx - px, qy - py, out double lat, out double lon);
                SetView(lat, lon);
            }
        }

        void BeginGesture(Hand a, Hand b)
        {
            double px = b == null ? a.X : 0.5 * (a.X + b.X), py = b == null ? a.Y : 0.5 * (a.Y + b.Y);
            PaperToLatLon(px, py, out m_AnchorLat, out m_AnchorLon);
            m_GestureStartZoom = m_Zoom;
            m_GestureStartDist = b == null ? 0 : Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
        }

        /// <summary>True when a grip at this world point would take hold of the sheet.</summary>
        public bool InReach(Vector3 world)
        {
            Vector3 local = transform.InverseTransformPoint(world);
            return Mathf.Abs(local.x) <= PaperHalf.x + GrabSlack && Mathf.Abs(local.z) <= PaperHalf.y + GrabSlack
                   && local.y >= -GrabSlack && local.y <= GrabHeight;
        }

        void ReadHand(Hand h, Transform hand, InputAction grip)
        {
            bool gripped = grip != null && grip.IsPressed();
            if (hand == null || !hand.gameObject.activeInHierarchy)
            {
                h.Over = h.Grabbing = false;
                h.Gripped = gripped;
                return;
            }
            Vector3 local = transform.InverseTransformPoint(hand.position);
            h.X = local.x; h.Y = local.z;
            h.Over = InReach(hand.position);
            if (gripped && !h.Gripped && h.Over) h.Grabbing = true;
            if (!gripped) h.Grabbing = false;
            h.Gripped = gripped;
        }

        // ---- Rebuild ---------------------------------------------------------------------------------------

        void Rebuild()
        {
            m_Dirty = false;
            var v = View;
            Vector2 map = MapHalf;
            m_Ink.Clear();
            m_Labels.Begin();
            var bounds = SheetGraticule.Build(v, map, Band, m_Ink, m_Labels, MarginLabelCap);
            DrawCoast(v, bounds, map);
            SheetGraticule.ScaleBar(v, map, m_Ink, m_Labels, MarginLabelCap);
            BuildPlot(v, map);
            m_Ink.Apply(m_InkMesh, new Bounds(Vector3.zero, new Vector3(PaperHalf.x * 2 + 0.02f, 0.01f, PaperHalf.y * 2 + 0.02f)));
            m_Labels.End();
        }

        void DrawCoast(in SheetProjection.View v, in SheetGraticule.Bounds b, Vector2 map)
        {
            double hw = HalfWidthNm;
            var set = Coastlines.Load(hw > 700 ? CoastDetail.Coarse : hw > 120 ? CoastDetail.Medium : CoastDetail.Fine);
            if (set == null) return;
            Color ink = CoastInk.linear;
            double near = 3.0 * Math.Sqrt(map.x * map.x + map.y * map.y);
            var xs = new List<double>(); var ys = new List<double>();
            double[] ax = new double[0], ay = new double[0];
            for (int p = 0; p < set.PolylineCount; p++)
            {
                int bi = 4 * p;
                if (set.Bounds[bi + 2] < b.LatMin || set.Bounds[bi] > b.LatMax) continue;
                if (!b.PoleInView && !LonOverlap(set.Bounds[bi + 1], set.Bounds[bi + 3], b.LonMin, b.LonMax)) continue;
                int s0 = set.Start[p], s1 = set.Start[p + 1];
                int count = s1 - s0 + (set.Closed[p] ? 1 : 0);
                xs.Clear(); ys.Clear();
                for (int i = 0; i < count; i++)
                {
                    int vi = s0 + (i < s1 - s0 ? i : 0);
                    bool ok = SheetProjection.Forward(v, set.LatDeg[vi], set.LonDeg[vi], out double x, out double y);
                    if (!ok || Math.Abs(x) > near || Math.Abs(y) > near)
                    {
                        Flush(xs, ys, ref ax, ref ay, ink);
                        continue;
                    }
                    xs.Add(x); ys.Add(y);
                }
                Flush(xs, ys, ref ax, ref ay, ink);
            }
        }

        void Flush(List<double> xs, List<double> ys, ref double[] ax, ref double[] ay, Color ink)
        {
            if (xs.Count >= 2)
            {
                if (ax.Length < xs.Count) { ax = new double[xs.Count * 2]; ay = new double[xs.Count * 2]; }
                xs.CopyTo(ax); ys.CopyTo(ay);
                m_Ink.Polyline(ax, ay, xs.Count, 0.00010f, ink, 0.9f, true);
            }
            xs.Clear(); ys.Clear();
        }

        static bool LonOverlap(double a0, double a1, double b0, double b1)
        {
            for (int k = -1; k <= 1; k++)
                if (a1 + 360 * k >= b0 && a0 + 360 * k <= b1) return true;
            return false;
        }

        void BuildPlot(in SheetProjection.View v, Vector2 map)
        {
            m_CurveCount = 0;
            m_Obstacles.Clear();
            int marks = 0;
            if (m_Prims.Length != m_Sights.Count) m_Prims = new SheetSightPrimitives[m_Sights.Count];
            for (int i = 0; i < m_Sights.Count; i++)
            {
                var s = m_Sights[i];
                Vec3d gp = SheetProjection.ToVector(s.GpLatDeg, s.GpLonDeg);
                Vec3d ap = SheetProjection.ToVector(s.ApLatDeg, s.ApLonDeg);
                Vec3d foot = SheetProjection.ToVector(s.FootLatDeg, s.FootLonDeg);
                Vec3d e1 = SheetProjection.ToVector(s.Lop1LatDeg, s.Lop1LonDeg);
                Vec3d e2 = SheetProjection.ToVector(s.Lop2LatDeg, s.Lop2LonDeg);

                SheetCurve circle = SheetProjection.Circle(v, gp, s.RadiusDeg);
                SheetCurve az = SheetProjection.GreatCircleArc(v, s.InterceptNm < 0 ? foot : ap, gp);
                SheetCurve icpt = SheetProjection.GreatCircleArc(v, ap, foot);
                SheetCurve lop = SheetProjection.GreatCircleArc(v, e1, e2);
                float fadeIcpt = Smooth(0.002, 0.006, icpt.S1 - icpt.S0);
                float fadeLop = Smooth(0.004, 0.012, lop.S1 - lop.S0);
                Color ink = DeskPalette.Ink(s.ColourIndex);

                var prim = new SheetSightPrimitives
                {
                    Circle = SheetPlotCurve.From(circle, 0.00017f, 0.92f),
                    Azimuth = SheetPlotCurve.From(az, 0.00008f, 0.40f),
                    Intercept = SheetPlotCurve.From(icpt, 0.00011f, 0.85f * fadeIcpt),
                    Lop = SheetPlotCurve.From(lop, 0.00016f, 0.95f * fadeLop),
                };
                m_Prims[i] = prim;
                AddCurve(prim.Circle, ink, 0.12f);
                AddCurve(prim.Azimuth, Graphite, 0.7f);
                AddCurve(prim.Intercept, Graphite, 0.6f);
                AddCurve(prim.Lop, GraphiteDark, 0.45f);

                // Obstacles for the fix label: the line of position and the intercept, where drawn.
                SheetProjection.PointAt(lop, lop.S0, out double x0, out double y0);
                SheetProjection.PointAt(lop, lop.S1, out double x1, out double y1);
                if (fadeLop > 0.01f) { m_Obstacles.Add(x0); m_Obstacles.Add(y0); m_Obstacles.Add(x1); m_Obstacles.Add(y1); }
                if (fadeIcpt > 0.01f)
                {
                    SheetProjection.PointAt(icpt, icpt.S0, out double i0x, out double i0y);
                    SheetProjection.PointAt(icpt, icpt.S1, out double i1x, out double i1y);
                    m_Obstacles.Add(i0x); m_Obstacles.Add(i0y); m_Obstacles.Add(i1x); m_Obstacles.Add(i1y);
                }

                // The circle near the fix is an obstacle too.
                if (m_HasFix && SheetProjection.Forward(v, m_FixLat, m_FixLon, out double ofx, out double ofy))
                {
                    double sf = SheetProjection.ArcParameter(circle, ofx, ofy);
                    for (int k = -2; k < 2; k++)
                    {
                        SheetProjection.PointAt(circle, sf + k * 0.02, out double ax0, out double ay0);
                        SheetProjection.PointAt(circle, sf + (k + 1) * 0.02, out double ax1, out double ay1);
                        m_Obstacles.Add(ax0); m_Obstacles.Add(ay0); m_Obstacles.Add(ax1); m_Obstacles.Add(ay1);
                    }
                }

                // At ocean scale the GP, when on the sheet, gets a dot and the body's name.
                float gpAlpha = 1f - fadeLop;
                bool gpNamed = false;
                if (SheetProjection.Forward(v, gp, out double gx, out double gy) && Inside(gx, gy, map, 0.002))
                {
                    if (marks < MaxMarks - 4) SetMark(marks++, gx, gy, 0, gpAlpha, ink, 0.0009f);
                    m_Labels.Add(s.Label, gx + 0.0022, gy, SightLabelCap, ink, gpAlpha, TextAlignmentOptions.Left);
                    gpNamed = gpAlpha > 0.5f;
                }
                // The name also goes on the circle, beyond the end of the line of position (or 45 mm from the foot
                // while the line is short), on the side toward the right of the sheet, as a navigator labels a line.
                if (!gpNamed)
                {
                    SheetProjection.Forward(v, foot, out double footX, out double footY);
                    double sFoot = SheetProjection.ArcParameter(circle, footX, footY);
                    double reach = Math.Max(0.5 * (lop.S1 - lop.S0) + 0.004, 0.045);
                    double bestX = double.NegativeInfinity, lx = 0, ly = 0, tx = 1, ty = 0;
                    for (int side = -1; side <= 1; side += 2)
                    {
                        double sl = sFoot + side * reach;
                        SheetProjection.PointAt(circle, sl, out double px, out double py);
                        if (!Inside(px, py, map, 0.006)) continue;
                        SheetProjection.PointAt(circle, sl + side * 0.001, out double qx, out double qy);
                        if (px > bestX) { bestX = px; lx = px; ly = py; tx = qx - px; ty = qy - py; }
                    }
                    if (bestX > double.NegativeInfinity)
                    {
                        double tl = Math.Max(Math.Sqrt(tx * tx + ty * ty), 1e-12);
                        bool rightward = tx >= 0;
                        // A little off the line, on its upper side.
                        double nx = -ty / tl, ny = tx / tl;
                        if (ny < 0) { nx = -nx; ny = -ny; }
                        m_Labels.Add(s.Label, lx + nx * 0.0028, ly + ny * 0.0028, SightLabelCap, ink, 1f,
                            rightward ? TextAlignmentOptions.Left : TextAlignmentOptions.Right);
                    }
                }
            }

            if (m_HasDr && SheetProjection.Forward(v, m_DrLat, m_DrLon, out double drx, out double dry))
                SetMark(marks++, drx, dry, 1, 0.95f, GraphiteDark, 0.0024f);
            if (m_HasFix && SheetProjection.Forward(v, m_FixLat, m_FixLon, out double fx, out double fy))
            {
                SetMark(marks++, fx, fy, 2, 1f, GraphiteDark, 0.0024f);
                if (Inside(fx, fy, map, 0.0))
                {
                    // Beside the fix, in whichever of eight places keeps the two lines of text clearest of the plot.
                    double w = 7.6 * FixLabelCap, h = 3.4 * FixLabelCap, best = double.NegativeInfinity, bcx = fx, bcy = fy;
                    for (int k = 0; k < 48; k++)
                    {
                        double a = (k % 16) * Math.PI / 8, gap = 0.003 + 0.005 * (k / 16);
                        double dx = Math.Cos(a), dy = Math.Sin(a);
                        double t = gap + Math.Min(Math.Abs(dx) > 1e-6 ? 0.5 * w / Math.Abs(dx) : 1e9, Math.Abs(dy) > 1e-6 ? 0.5 * h / Math.Abs(dy) : 1e9);
                        double cx = fx + dx * t, cy = fy + dy * t;
                        if (!Inside(cx - 0.5 * w, cy - 0.5 * h, map, 0.002) || !Inside(cx + 0.5 * w, cy + 0.5 * h, map, 0.002)) continue;
                        double clear = 0.003;
                        for (int o = 0; o < m_Obstacles.Count; o += 4)
                            clear = Math.Min(clear, SegmentBoxDistance(m_Obstacles[o], m_Obstacles[o + 1], m_Obstacles[o + 2], m_Obstacles[o + 3], cx, cy, 0.5 * w, 0.5 * h));
                        double score = clear + (dx > 0.1 ? 0.0003 : 0) - 0.0005 * (k / 16);
                        if (score > best) { best = score; bcx = cx; bcy = cy; }
                    }
                    string text = DeskFormat.Latitude(m_FixLat) + "\n" + DeskFormat.Longitude(m_FixLon);
                    m_Labels.Add(text, bcx - 0.5 * w, bcy, FixLabelCap, GraphiteDark, 1f, TextAlignmentOptions.Left);
                }
            }
            m_StaticMarks = marks;

            for (int c = m_CurveCount; c < MaxCurves; c++) m_CurveA[c] = m_CurveB[c] = m_CurveC[c] = m_CurveD[c] = Vector4.zero;
        }

        void UpdateMarks()
        {
            int n = m_StaticMarks;
            foreach (var h in m_Hands)
            {
                if (!h.Over && !h.Grabbing) continue;
                if (n >= MaxMarks) break;
                SetMark(n++, h.X, h.Y, 3, h.Grabbing ? 0.10f : 0.05f, new Color(0.35f, 0.33f, 0.30f), h.Grabbing ? 0.035f : 0.028f);
            }
            for (int i = n; i < MaxMarks; i++) m_MarkA[i] = m_MarkB[i] = Vector4.zero;
            // The plot's arrays are per-renderer data (not material properties), so they go through a property block.
            if (m_PlotRenderer == null) return;
            m_PlotBlock ??= new MaterialPropertyBlock();
            m_PlotBlock.SetVectorArray(s_CurveA, m_CurveA);
            m_PlotBlock.SetVectorArray(s_CurveB, m_CurveB);
            m_PlotBlock.SetVectorArray(s_CurveC, m_CurveC);
            m_PlotBlock.SetVectorArray(s_CurveD, m_CurveD);
            m_PlotBlock.SetFloat(s_CurveCount, m_CurveCount);
            m_PlotBlock.SetVectorArray(s_MarkA, m_MarkA);
            m_PlotBlock.SetVectorArray(s_MarkB, m_MarkB);
            m_PlotBlock.SetFloat(s_MarkCount, n);
            m_PlotRenderer.SetPropertyBlock(m_PlotBlock);
        }

        static readonly int s_CurveA = Shader.PropertyToID("_CurveA"), s_CurveB = Shader.PropertyToID("_CurveB"),
            s_CurveC = Shader.PropertyToID("_CurveC"), s_CurveD = Shader.PropertyToID("_CurveD"),
            s_CurveCount = Shader.PropertyToID("_CurveCount"), s_MarkA = Shader.PropertyToID("_MarkA"),
            s_MarkB = Shader.PropertyToID("_MarkB"), s_MarkCount = Shader.PropertyToID("_MarkCount");

        void AddCurve(in SheetPlotCurve c, Color ink, float grain)
        {
            if (c.Alpha <= 0.002f || m_CurveCount >= MaxCurves) return;
            Color lin = ink.linear;
            int i = m_CurveCount++;
            m_CurveA[i] = new Vector4(c.Qx, c.Qy, c.Mx, c.My);
            m_CurveB[i] = new Vector4(c.K, c.S0, c.S1, c.Circumference);
            m_CurveC[i] = new Vector4(lin.r, lin.g, lin.b, c.Alpha);
            m_CurveD[i] = new Vector4(c.HalfWidth, grain, 0, 0);
        }

        void SetMark(int i, double x, double y, int kind, float alpha, Color ink, float radius)
        {
            Color lin = ink.linear;
            m_MarkA[i] = new Vector4((float)x, (float)y, kind, alpha);
            m_MarkB[i] = new Vector4(lin.r, lin.g, lin.b, radius);
        }

        // Distance from a segment to an axis-aligned box (centre, half sizes); 0 when they touch. Sampled; labels only.
        static double SegmentBoxDistance(double x0, double y0, double x1, double y1, double cx, double cy, double hx, double hy)
        {
            double best = double.MaxValue;
            for (int i = 0; i <= 32; i++)
            {
                double t = i / 32.0, x = x0 + (x1 - x0) * t - cx, y = y0 + (y1 - y0) * t - cy;
                double dx = Math.Max(Math.Abs(x) - hx, 0), dy = Math.Max(Math.Abs(y) - hy, 0);
                best = Math.Min(best, Math.Sqrt(dx * dx + dy * dy));
            }
            return best;
        }

        static bool Inside(double x, double y, Vector2 map, double margin) =>
            Math.Abs(x) <= map.x - margin && Math.Abs(y) <= map.y - margin;

        static float Smooth(double a, double b, double x)
        {
            double t = Math.Max(0.0, Math.Min(1.0, (x - a) / (b - a)));
            return (float)(t * t * (3 - 2 * t));
        }
    }
}
