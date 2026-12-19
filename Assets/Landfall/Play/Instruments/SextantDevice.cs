using System;
using System.Collections.Generic;
using System.Globalization;
using Landfall.Common;
using Landfall.Core;
using Landfall.Sky;
using TMPro;
using UnityEngine;

namespace Landfall.Play
{
    /// <summary>
    /// The hand-held marine sextant. The model comes from tools/art/sextant.py; the graduations, numerals,
    /// magnifier view, lines of sight and eyepiece portal are built here.
    /// <list type="bullet">
    /// <item>Rests in a felt-lined tray at the P2.1 cradle position; grab it with either hand (<see cref="Body"/>).</item>
    /// <item>Held low: two faint lines of sight (straight ahead, and where the index mirror looks); the magnifier on the
    /// index arm shows the arc pointer and the micrometer drum enlarged.</item>
    /// <item>Brought to the eye it seats: the model hides and a head-locked circular portal (<see cref="PortalDiameterDeg"/>)
    /// shows the scope image at optical infinity. Line of sight follows the head (lightly smoothed); roll follows
    /// the holding hand's twist since seating.</item>
    /// <item>Holding hand: thumbstick Y slews the arm (accelerating), thumbstick X turns the micrometer (detent per
    /// arcminute), A/X cycles the index shades, B/Y the horizon shades, trigger marks the sight. The other hand can
    /// also turn the drum by gripping it.</item>
    /// </list>
    /// The reading is exactly what the controls set: never snapped, assisted or corrected; only kept on the arc.
    /// <para>Debug keys: <c>sextant=held|eye</c> poses it in front of the head / at the eye without a hand;
    /// <c>sextant.reading=&lt;deg&gt;</c> sets the reading.</para>
    /// </summary>
    public sealed class SextantDevice : MonoBehaviour, ISextant
    {
        public const string ModelResource = "Instruments/Models/Sextant";
        public const string ViewShaderResource = "Instruments/SextantView";
        public const string LineShaderResource = "Instruments/SextantLine";
        public const string KeyMode = "sextant";
        public const string KeyReading = "sextant.reading";

        /// <summary>Tray centre on the chart table, BoatRoot space (P2.1 cradle at (0.40, 0.92, 0.46)); 3 cm to starboard
        /// clears the plotting sheet, and the grab volume stays clear of the chronometer's wheel and knob.</summary>
        public static readonly Vector3 CradlePosition = new Vector3(0.43f, 0.92f, 0.46f);
        /// <summary>Tray yaw: the telescope points to port (-X), the arc toward the player, numerals upright.</summary>
        public const float CradleYawDeg = -90f;

        public const double MinReadingDeg = -5.0, MaxReadingDeg = 125.0;
        public const float PortalDiameterDeg = 35f;
        
        // Seating: the eyepiece within SeatDistance of the eye (and the telescope within SeatAngleDeg of the gaze)
        // seats it; moving the hand so the eyepiece would be UnseatDistance away unseats it.
        public const float SeatDistance = 0.10f, UnseatDistance = 0.16f, SeatAngleDeg = 55f;
        const float LineOfSightSmoothing = 0.045f, RollSmoothing = 0.06f, MaxRollDeg = 100f;

        // Arm: coarse degrees per second at full stick, fine arcminutes per second at full stick (cubic response),
        // both multiplied by up to Acceleration over AccelerationSeconds of continuous push.
        const float StickDeadzone = 0.15f;
        const double CoarseMinDegPerSec = 1.5, CoarseMaxDegPerSec = 20.0;
        const double FineMinArcminPerSec = 0.25, FineMaxArcminPerSec = 12.0;
        const double Acceleration = 3.0, AccelerationSeconds = 1.5;

        // Geometry mirrored from tools/art/sextant.py (Unity frame of the model, metres).
        const float PivotY = 0.058f, PivotZ = 0.093f, LimbX = 0.0327f, ArmZeroDeg = -27f;  // P_Y, P_Z, X_LIMB, PHI0
        const float DrumRadius = 0.013f, BandHalf = 0.00375f;                               // DRUM_R, S_BAND about S_BAND_C
        const float VernierRadius = 0.0134f, VernierNear = -0.00405f;                       // VERN_R, S_VERN[1] - S_BAND_C
        const float DrumIndexDeg = -27f;     // the drum index (vernier zero) on the rim, about drum +Z from local -X
        const float LensRadius = 0.0125f;    // LENS_GLASS
        // What the magnifier shows: a disc of MagnifierField radius on the drum, between the index and the vernier
        // middle, at the band's vernier edge (drum frame). About 2x at reading distance.
        const float MagnifierField = 0.0062f, MagnifierAngleDeg = -13.5f, MagnifierZ = -0.0039f;

        static readonly Color Engraving = new Color(0.07f, 0.06f, 0.05f);

        // ------------------------------------------------------------------ ISextant

        public bool Held => m_Debug != DebugMode.None || (Body != null && Body.IsHeld);
        public bool AtEye => m_AtEye;
        public double ReadingDeg { get; private set; }
        public SkyTarget Target { get; private set; }
        public event Action ReadingChanged;
        public event Action<SightMark> SightMarked;

        /// <summary>The grabbable instrument (its home is the tray).</summary>
        public Holdable Body { get; private set; }
        /// <summary>Index shades swung in (0..4) and horizon shades swung in (0..3).</summary>
        public int IndexShade { get; private set; }
        public int HorizonShade { get; private set; }
        /// <summary>Telescope pose while at the eye (+Z line of sight, +Y frame up), world space.</summary>
        public Quaternion TelescopeRotation => m_Telescope;
        public int MarkCount { get; private set; }

        enum DebugMode { None, Held, Eye }

        InstrumentsRoot m_Root;
        Transform m_Model, m_ArmPivot, m_Drum, m_IndexMirror, m_HorizonMirror, m_Lens;
        readonly List<Transform> m_IndexShades = new List<Transform>(), m_HorizonShades = new List<Transform>();
        readonly List<float> m_IndexShadeT = new List<float>(), m_HorizonShadeT = new List<float>();
        Renderer[] m_ModelRenderers;
        GripControl m_DrumGrip;

        DebugMode m_Debug;
        bool m_AtEye;
        Quaternion m_HandAtSeat;
        Vector3 m_LineOfSight;
        float m_Roll;
        Quaternion m_Telescope = Quaternion.identity;
        double m_StickHold;
        long m_LastMinute;

        GameObject m_Portal;
        Material m_PortalMaterial;
        LineRenderer m_DirectLine, m_IndexLine;
        Camera m_MagnifierCamera;
        RenderTexture m_MagnifierTexture;
        Material m_LensMaterial;
        Renderer m_LensView;

        static readonly int MainTexId = Shader.PropertyToID("_MainTex");
        static readonly int ViewRotationId = Shader.PropertyToID("_ViewRotation");
        static readonly int ScaleId = Shader.PropertyToID("_Scale");
        static readonly int RadiusId = Shader.PropertyToID("_Radius");
        static readonly int RimId = Shader.PropertyToID("_Rim");
        static readonly int ZTestId = Shader.PropertyToID("_ZTest");
        static readonly int ZWriteId = Shader.PropertyToID("_ZWrite");

        // ------------------------------------------------------------------ install

        /// <summary>Builds the tray and the sextant under the boat. Called by InstrumentsRoot.Install.</summary>
        public static SextantDevice Install(InstrumentsRoot root)
        {
            var go = new GameObject("Sextant");
            go.transform.SetParent(root.BoatRoot, false);
            go.transform.localPosition = CradlePosition;
            go.transform.localRotation = Quaternion.Euler(0f, CradleYawDeg, 0f);
            var d = go.AddComponent<SextantDevice>();
            d.Build(root);
            return d;
        }

        void Build(InstrumentsRoot root)
        {
            m_Root = root;
            var body = new GameObject("Sextant Body");
            body.SetActive(false);
            body.transform.SetParent(transform, false);
            var prefab = Resources.Load<GameObject>(ModelResource);
            if (prefab == null) throw new InvalidOperationException($"SextantDevice: Resources/{ModelResource} is missing (run tools/art/build.sh sextant).");
            m_Model = Instantiate(prefab, body.transform, false).transform;
            m_Model.name = "Model";
            m_ArmPivot = Find("ArmPivot");
            m_Drum = Find("Drum");
            m_IndexMirror = Find("IndexMirrorCentre");
            m_HorizonMirror = Find("HorizonMirrorCentre");
            m_Lens = Find("LensCentre");
            for (int k = 0; k < 4; k++) { m_IndexShades.Add(Find("IndexShadePivot" + k)); m_IndexShadeT.Add(0f); }
            for (int k = 0; k < 3; k++) { m_HorizonShades.Add(Find("HorizonShadePivot" + k)); m_HorizonShadeT.Add(0f); }

            // Rest: the model's Cradle node (its feet, +Y up) sits on the felt.
            var cradle = Find("Cradle");
            var rest = Holdable.Compose(new Pose(new Vector3(0f, TrayBase + TrayFelt, 0f), Quaternion.identity),
                Holdable.Inverse(new Pose(m_Model.InverseTransformPoint(cradle.position), Quaternion.Inverse(m_Model.rotation) * cradle.rotation)));
            body.transform.localPosition = rest.position;
            body.transform.localRotation = rest.rotation;
            var footprint = Footprint(m_Model, transform);
            rest.position -= new Vector3(footprint.center.x, 0f, footprint.center.z);
            body.transform.localPosition = rest.position;
            BuildTray(transform, footprint.size.x + 0.03f, footprint.size.z + 0.03f);

            BuildArcScale();
            BuildDrumScale();
            BuildLens();
            BuildDrumGrip();
            m_ModelRenderers = m_Model.GetComponentsInChildren<Renderer>(true);

            // Grab volume: the frame, mirrors, telescope and handle, but not the drum (the other hand turns it).
            var box = body.AddComponent<BoxCollider>();
            box.center = new Vector3(0.040f, -0.0015f, 0.0975f);
            box.size = new Vector3(0.14f, 0.173f, 0.275f);
            Body = body.AddComponent<Holdable>();
            Body.colliders.Clear();
            Body.colliders.Add(box);
            Body.interactionManager = root.Rig.InteractionManager;
            Body.SetHome(transform, rest);
            Body.OverridePose = _ => m_AtEye ? EyePose() : (Pose?)null;
            Body.Released += _ => Unseat();
            body.SetActive(true);

            BuildLines();
            BuildPortal(root.Rig);
            BuildMagnifierCamera();

            SetReading(DebugHooks.GetDouble(KeyReading, 0.0), ticks: false);
            m_LastMinute = WholeMinutes(ReadingDeg);
            ApplyDebugMode(DebugHooks.Get(KeyMode));
            DebugHooks.Changed += OnHookChanged;
        }

        Transform Find(string name)
        {
            foreach (var t in m_Model.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            throw new InvalidOperationException($"SextantDevice: node '{name}' not found in {ModelResource}; rebuild with tools/art/build.sh sextant.");
        }

        const float TrayBase = 0.012f, TrayFelt = 0.003f;

        // Axis-aligned bounds of the model's meshes in the frame of `space` (works while inactive).
        static Bounds Footprint(Transform model, Transform space)
        {
            var b = new Bounds();
            bool first = true;
            foreach (var f in model.GetComponentsInChildren<MeshFilter>(true))
            {
                if (f.sharedMesh == null) continue;
                var mb = f.sharedMesh.bounds;
                var m = space.worldToLocalMatrix * f.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    var c = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    var p = m.MultiplyPoint3x4(c);
                    if (first) { b = new Bounds(p, Vector3.zero); first = false; }
                    else b.Encapsulate(p);
                }
            }
            return b;
        }

        // A mahogany tray with a felt bed and a low rim, w (local X) by d (local Z), centred on the origin.
        static void BuildTray(Transform parent, float w, float d)
        {
            const float rimW = 0.014f, rimH = 0.024f;
            var wood = InstrumentMaterials.Get(InstrumentMaterials.Wood);
            KitMeshes.CreateRenderer("Tray", parent, KitMeshes.RoundedBox(new Vector3(w, TrayBase, d), 0.004f, 3, "SextantTray"), wood)
                .transform.localPosition = new Vector3(0f, TrayBase * 0.5f, 0f);
            KitMeshes.CreateRenderer("Felt", parent, KitMeshes.RoundedBox(new Vector3(w - 2f * rimW, TrayFelt * 2f, d - 2f * rimW), 0.0015f, 2, "SextantFelt"),
                InstrumentMaterials.Get(InstrumentMaterials.Felt)).transform.localPosition = new Vector3(0f, TrayBase, 0f);
            var side = KitMeshes.RoundedBox(new Vector3(rimW, rimH, d), 0.004f, 3, "SextantTrayRimSide");
            var end = KitMeshes.RoundedBox(new Vector3(w - 2f * rimW + 0.002f, rimH, rimW), 0.004f, 3, "SextantTrayRimEnd");
            for (int s = -1; s <= 1; s += 2)
            {
                KitMeshes.CreateRenderer("Rim", parent, side, wood).transform.localPosition = new Vector3(s * (w - rimW) * 0.5f, rimH * 0.5f, 0f);
                KitMeshes.CreateRenderer("Rim", parent, end, wood).transform.localPosition = new Vector3(0f, rimH * 0.5f, s * (d - rimW) * 0.5f);
            }
        }

        // ------------------------------------------------------------------ engraving

        // Degree graduations -5..125 on the silvered limb (every degree, longer every 5 and 10), numerals every 10.
        void BuildArcScale()
        {
            var scale = new GameObject("Arc Scale").transform;
            scale.SetParent(m_Model, false);
            scale.localPosition = new Vector3(LimbX - 0.00004f, PivotY, PivotZ);
            var q = new QuadBuilder();
            const float rOut = 0.1600f;
            for (int deg = (int)MinReadingDeg; deg <= (int)MaxReadingDeg; deg++)
            {
                float phi = (ArmZeroDeg + deg * 0.5f) * Mathf.Deg2Rad;
                var u = new Vector3(0f, -Mathf.Cos(phi), Mathf.Sin(phi));
                var t = new Vector3(0f, Mathf.Sin(phi), Mathf.Cos(phi));
                bool ten = deg % 10 == 0, five = deg % 5 == 0;
                float rIn = ten ? 0.1535f : five ? 0.1552f : 0.1570f;
                float hw = (ten ? 0.00021f : 0.00016f);
                q.Quad(u * rIn - t * hw, u * rIn + t * hw, u * rOut + t * hw, u * rOut - t * hw, Vector3.left);
                if (ten && deg >= 0 && deg <= 120)
                {
                    var label = KitText.CreateLabel(scale, deg.ToString(CultureInfo.InvariantCulture), 0.0041f, Engraving, name: "Arc " + deg);
                    label.characterSpacing = -4f; // three-figure numerals keep a gap between them
                    label.transform.localPosition = u * 0.1478f;
                    label.transform.localRotation = Quaternion.LookRotation(Vector3.right, -u);
                    label.fontStyle = FontStyles.Bold;
                }
            }
            q.Create("Arc Graduations", scale);
        }

        // Drum: 60 minute lines (numerals every 5) on the band; vernier: 10 divisions spanning 9 minutes, on the rim.
        void BuildDrumScale()
        {
            var drum = new GameObject("Drum Scale").transform;
            drum.SetParent(m_Drum, false);
            var q = new QuadBuilder();
            const float r = DrumRadius + 0.00004f, z0 = -BandHalf + 0.0002f;
            for (int k = 0; k < 60; k++)
            {
                float a = DrumIndexDeg + 6f * k;
                bool five = k % 5 == 0, ten = k % 10 == 0;
                float len = ten ? 0.0031f : five ? 0.0025f : 0.0016f;
                CylinderLine(q, r, a, z0, z0 + len, 0.00011f);
                if (five)
                {
                    var label = KitText.CreateLabel(drum, k.ToString(CultureInfo.InvariantCulture), 0.0017f, Engraving, name: "Drum " + k);
                    label.transform.localPosition = OnCylinder(r + 0.00002f, a, 0.0020f);
                    label.transform.localRotation = Quaternion.AngleAxis(a, Vector3.forward) * Quaternion.LookRotation(Vector3.right, Vector3.up);
                    label.fontStyle = FontStyles.Bold;
                }
            }
            q.Create("Drum Graduations", drum);

            var vernier = new GameObject("Vernier Scale").transform;
            vernier.SetParent(m_Drum.parent, false);
            vernier.localPosition = m_Drum.localPosition;
            vernier.localRotation = m_Drum.localRotation;
            var v = new QuadBuilder();
            const float rv = VernierRadius + 0.00004f, zv = VernierNear - 0.0001f;
            for (int j = 0; j <= 10; j++)
            {
                float a = DrumIndexDeg + 5.4f * j;
                bool major = j % 5 == 0;
                CylinderLine(v, rv, a, zv - (major ? 0.0021f : 0.0013f), zv, 0.0001f);
                if (major)
                {
                    var label = KitText.CreateLabel(vernier, j.ToString(CultureInfo.InvariantCulture), 0.0010f, Engraving, name: "Vernier " + j);
                    label.transform.localPosition = OnCylinder(rv + 0.00002f, a, zv - 0.0030f);
                    label.transform.localRotation = Quaternion.AngleAxis(a, Vector3.forward) * Quaternion.LookRotation(Vector3.right, Vector3.up);
                }
            }
            v.Create("Vernier Graduations", vernier);
        }

        // Point on a cylinder about local +Z: angle a (degrees) from local -X toward -Y, radius r, axial z.
        static Vector3 OnCylinder(float r, float aDeg, float z)
        {
            float a = aDeg * Mathf.Deg2Rad;
            return new Vector3(-r * Mathf.Cos(a), -r * Mathf.Sin(a), z);
        }

        static void CylinderLine(QuadBuilder q, float r, float aDeg, float z0, float z1, float halfWidth)
        {
            float a = aDeg * Mathf.Deg2Rad;
            var n = new Vector3(-Mathf.Cos(a), -Mathf.Sin(a), 0f);
            var t = new Vector3(Mathf.Sin(a), -Mathf.Cos(a), 0f) * halfWidth;
            var c0 = n * r + Vector3.forward * z0;
            var c1 = n * r + Vector3.forward * z1;
            q.Quad(c0 - t, c0 + t, c1 + t, c1 - t, n);
        }

        sealed class QuadBuilder
        {
            readonly List<Vector3> m_V = new List<Vector3>(), m_N = new List<Vector3>();
            readonly List<int> m_T = new List<int>();

            // Double-sided quad a b c d with the given front normal.
            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal)
            {
                for (int side = 0; side < 2; side++)
                {
                    int i = m_V.Count;
                    var n = side == 0 ? normal : -normal;
                    m_V.Add(a); m_V.Add(b); m_V.Add(c); m_V.Add(d);
                    for (int k = 0; k < 4; k++) m_N.Add(n);
                    if (side == 0) { m_T.Add(i); m_T.Add(i + 1); m_T.Add(i + 2); m_T.Add(i); m_T.Add(i + 2); m_T.Add(i + 3); }
                    else { m_T.Add(i); m_T.Add(i + 2); m_T.Add(i + 1); m_T.Add(i); m_T.Add(i + 3); m_T.Add(i + 2); }
                }
            }

            public void Create(string name, Transform parent)
            {
                var mesh = new Mesh { name = name };
                mesh.SetVertices(m_V);
                mesh.SetNormals(m_N);
                var white = new Color32[m_V.Count];
                for (int i = 0; i < white.Length; i++) white[i] = new Color32(255, 255, 255, 255);
                mesh.colors32 = white;
                mesh.SetTriangles(m_T, 0);
                mesh.RecalculateBounds();
                KitMeshes.CreateRenderer(name, parent, mesh, InstrumentMaterials.Get(InstrumentMaterials.Enamel));
            }
        }

        // ------------------------------------------------------------------ magnifier, lines, portal

        // The magnifier glass shows the drum's read line and vernier enlarged: a camera at the eye frames a small fixed
        // field there, and the glass maps it over its own outline as seen from the eye (no parallax to chase).
        void BuildLens()
        {
            var shader = Resources.Load<Shader>(ViewShaderResource);
            if (shader == null) { Debug.LogError($"SextantDevice: Resources/{ViewShaderResource} is missing."); return; }
            m_LensMaterial = new Material(shader) { name = "Sextant Magnifier", renderQueue = 2450 };
            m_LensMaterial.SetFloat(RadiusId, 2f);
            m_LensMaterial.SetFloat(RimId, 0f);
            m_LensMaterial.SetFloat(ZTestId, (float)UnityEngine.Rendering.CompareFunction.LessEqual);
            m_LensMaterial.SetFloat(ZWriteId, 1f);
            var profile = new List<Vector2> { new Vector2(0f, 0f), new Vector2(LensRadius - 0.0002f, 0f) };
            m_LensView = KitMeshes.CreateRenderer("Magnifier View", m_Lens, KitMeshes.Lathe(profile, 48, name: "SextantLensDisc"), m_LensMaterial);
            // Lathe discs lie in local XZ facing +Y; the lens axis is the model's X. Sit just proud of the glass, viewer side.
            m_LensView.transform.localPosition = new Vector3(-0.0019f, 0f, 0f);
            m_LensView.transform.localRotation = Quaternion.AngleAxis(90f, Vector3.forward);
            m_LensView.enabled = false;
        }

        void BuildMagnifierCamera()
        {
            m_MagnifierTexture = new RenderTexture(512, 512, 16, RenderTextureFormat.ARGB32) { name = "Sextant Magnifier", antiAliasing = 4 };
            var go = new GameObject("Magnifier Camera");
            go.transform.SetParent(transform, false);
            m_MagnifierCamera = go.AddComponent<Camera>();
            m_MagnifierCamera.targetTexture = m_MagnifierTexture;
            m_MagnifierCamera.clearFlags = CameraClearFlags.SolidColor;
            m_MagnifierCamera.backgroundColor = new Color(0.02f, 0.02f, 0.02f, 1f);
            m_MagnifierCamera.allowHDR = false;
            m_MagnifierCamera.useOcclusionCulling = false;
            m_MagnifierCamera.depth = -10f;
            m_MagnifierCamera.enabled = false;
            if (m_LensMaterial != null) m_LensMaterial.SetTexture(MainTexId, m_MagnifierTexture);
        }

        void BuildLines()
        {
            var shader = Resources.Load<Shader>(LineShaderResource);
            if (shader == null) { Debug.LogError($"SextantDevice: Resources/{LineShaderResource} is missing."); return; }
            var material = new Material(shader) { name = "Sextant Line of Sight" };
            m_DirectLine = Line("Line of Sight (direct)", material);
            m_IndexLine = Line("Line of Sight (index mirror)", material);
        }

        LineRenderer Line(string name, Material material)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var l = go.AddComponent<LineRenderer>();
            l.sharedMaterial = material;
            l.useWorldSpace = true;
            l.positionCount = 2;
            l.widthCurve = AnimationCurve.Linear(0f, 0.0012f, 1f, 0.05f);
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(new Color(1f, 0.93f, 0.80f), 0f), new GradientColorKey(new Color(1f, 0.93f, 0.80f), 1f) },
                new[] { new GradientAlphaKey(0.55f, 0f), new GradientAlphaKey(0.25f, 0.15f), new GradientAlphaKey(0f, 1f) });
            l.colorGradient = g;
            l.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            l.receiveShadows = false;
            l.enabled = false;
            return l;
        }

        // A head-locked quad that carries the eyepiece image; the shader masks it to a circle at infinity.
        void BuildPortal(Rig rig)
        {
            var shader = Resources.Load<Shader>(ViewShaderResource);
            if (shader == null) return;
            m_PortalMaterial = new Material(shader) { name = "Sextant Eyepiece", renderQueue = 4000 };
            float half = Mathf.Tan(PortalDiameterDeg * 0.5f * Mathf.Deg2Rad);
            m_PortalMaterial.SetFloat(ScaleId, 0.5f / half);
            m_PortalMaterial.SetFloat(RadiusId, 0.5f);
            m_PortalMaterial.SetFloat(RimId, 0.06f);
            m_PortalMaterial.SetFloat(ZTestId, (float)UnityEngine.Rendering.CompareFunction.Always);
            m_Portal = new GameObject("Sextant Eyepiece");
            m_Portal.transform.SetParent(rig.Head, false);
            const float z = 0.5f;
            float e = z * half * 1.25f;
            var mesh = new Mesh { name = "SextantEyepiece" };
            mesh.SetVertices(new List<Vector3> { new Vector3(-e, -e, z), new Vector3(-e, e, z), new Vector3(e, e, z), new Vector3(e, -e, z) });
            mesh.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0);
            mesh.bounds = new Bounds(new Vector3(0f, 0f, z), new Vector3(2f * e, 2f * e, 0.01f));
            var r = KitMeshes.CreateRenderer("Portal", m_Portal.transform, mesh, m_PortalMaterial);
            r.gameObject.layer = m_Portal.layer;
            m_Portal.SetActive(false);
        }

        // ------------------------------------------------------------------ reading

        /// <summary>Sets the reading (kept on the arc, otherwise exactly as given) and turns the arm and drum.</summary>
        public void SetReading(double deg) => SetReading(deg, ticks: false);

        void SetReading(double deg, bool ticks)
        {
            if (double.IsNaN(deg)) return;
            deg = Math.Max(MinReadingDeg, Math.Min(MaxReadingDeg, deg));
            bool changed = deg != ReadingDeg;
            ReadingDeg = deg;
            if (m_ArmPivot != null) m_ArmPivot.localRotation = Quaternion.AngleAxis((float)(-deg * 0.5), Vector3.right);
            if (m_Drum != null) m_Drum.localRotation = Quaternion.AngleAxis((float)(-360.0 * (deg - Math.Floor(deg))), Vector3.forward);
            long minute = WholeMinutes(deg);
            if (ticks && minute != m_LastMinute)
            {
                var hand = Body != null ? Body.Holder : null;
                if (m_DrumGrip != null && m_DrumGrip.IsHeld) hand = m_DrumGrip.Holder;
                if (hand != null) hand.Detent(0.6f);
                InstrumentAudio.PlayIfAvailable(InstrumentSound.Detent, m_Drum != null ? m_Drum.position : transform.position);
            }
            m_LastMinute = minute;
            if (changed) ReadingChanged?.Invoke();
        }

        // Whole arcminutes of a reading as the arc and drum show it (Core decomposition).
        static long WholeMinutes(double deg)
        {
            Sextant.Decompose(deg, out int arc, out int drum, out _);
            return arc * 60L + drum;
        }

        /// <summary>The true angle between the two lines of sight: reading minus the instrument's index error.</summary>
        public double OpticalAngleDeg =>
            Sextant.AngleFromReading(ReadingDeg, World.Instance != null ? World.Instance.SextantIndexErrorArcmin : 0.0);

        /// <summary>Where the index mirror looks, world space (the frame turned up by the optical angle).</summary>
        public Vector3 IndexLineOfSight
        {
            get
            {
                float a = (float)(OpticalAngleDeg * Math.PI / 180.0);
                var rot = m_AtEye ? m_Telescope : Body.transform.rotation;
                return rot * new Vector3(0f, Mathf.Sin(a), Mathf.Cos(a));
            }
        }

        void BuildDrumGrip()
        {
            var go = new GameObject("Drum Grip");
            go.SetActive(false);
            go.transform.SetParent(m_Drum.parent, false);
            go.transform.localPosition = m_Drum.localPosition;
            go.transform.localRotation = m_Drum.localRotation;
            var sphere = go.AddComponent<SphereCollider>();
            sphere.radius = 0.017f;
            m_DrumGrip = go.AddComponent<GripControl>();
            m_DrumGrip.interactionManager = m_Root.Rig.InteractionManager;
            m_DrumGrip.TwistAxis = Vector3.forward;
            m_DrumGrip.HeldUpdate += g => SetReading(ReadingDeg - g.TwistDeltaDeg / 360.0, ticks: true);
            go.SetActive(true);
        }

        // ------------------------------------------------------------------ per frame

        void Update()
        {
            var hand = Body.Holder;
            if (hand != null && m_Debug == DebugMode.None)
            {
                UpdateSeat(hand);
                UpdateArm(hand);
                if (hand.PrimaryPressedThisFrame) CycleShade(index: true);
                if (hand.SecondaryPressedThisFrame) CycleShade(index: false);
                if (hand.TriggerPressedThisFrame) Mark();
            }
            AnimateShades();
            if (m_AtEye) UpdateTelescope(hand);
            UpdateTarget();
        }

        void UpdateSeat(HandInput hand)
        {
            var head = m_Root.Rig.Head;
            var free = Holdable.Compose(hand.Pose, Body.HandOffset);
            float distance = Vector3.Distance(free.position, head.position);
            if (!m_AtEye && distance < SeatDistance && Vector3.Angle(free.rotation * Vector3.forward, head.forward) < SeatAngleDeg) Seat(hand);
            else if (m_AtEye && distance > UnseatDistance) Unseat();
        }

        void Seat(HandInput hand)
        {
            m_AtEye = true;
            m_HandAtSeat = hand != null ? hand.Pose.rotation : Quaternion.identity;
            m_LineOfSight = m_Root.Rig.Head.forward;
            m_Roll = 0f;
            m_Telescope = TelescopeFrom(m_LineOfSight, m_Roll);
            if (hand != null) hand.Pulse(0.3f, 0.04f);
            InstrumentAudio.PlayIfAvailable(InstrumentSound.Seat, m_Root.Rig.Head.position);
            SetModelVisible(false);
            m_Portal.SetActive(true);
            DriveScope();
        }

        void Unseat()
        {
            if (!m_AtEye) return;
            m_AtEye = false;
            SetModelVisible(true);
            m_Portal.SetActive(false);
            Scope?.SetActive(false);
        }

        void UpdateTelescope(HandInput hand)
        {
            var head = m_Root.Rig.Head;
            float dt = Time.deltaTime;
            m_LineOfSight = Vector3.Slerp(m_LineOfSight, head.forward, 1f - Mathf.Exp(-dt / LineOfSightSmoothing)).normalized;
            float roll = 0f;
            if (hand != null)
            {
                var delta = hand.Pose.rotation * Quaternion.Inverse(m_HandAtSeat);
                if (delta.w < 0f) delta = new Quaternion(-delta.x, -delta.y, -delta.z, -delta.w);
                roll = 2f * Mathf.Atan2(Vector3.Dot(new Vector3(delta.x, delta.y, delta.z), head.forward), delta.w) * Mathf.Rad2Deg;
                roll = Mathf.Clamp(roll, -MaxRollDeg, MaxRollDeg);
            }
            m_Roll = Mathf.Lerp(m_Roll, roll, 1f - Mathf.Exp(-dt / RollSmoothing));
            m_Telescope = TelescopeFrom(m_LineOfSight, m_Roll);
            DriveScope();
        }

        Quaternion TelescopeFrom(Vector3 forward, float rollDeg)
        {
            var up = Vector3.ProjectOnPlane(m_Root.Rig.Head.up, forward);
            if (up.sqrMagnitude < 1e-6f) up = Vector3.ProjectOnPlane(Vector3.up, forward);
            return Quaternion.LookRotation(forward, Quaternion.AngleAxis(rollDeg, forward) * up.normalized);
        }

        static IScopeOptics Scope => SkyRoot.Instance != null ? SkyRoot.Instance.Scope : null;

        void DriveScope()
        {
            var scope = Scope;
            if (scope == null) return;
            scope.SetActive(true);
            scope.SetPose(m_Root.Rig.Head.position, m_Telescope);
            scope.SetAngle(OpticalAngleDeg);
            scope.SetShades(IndexShade, HorizonShade);
            if (m_PortalMaterial != null && m_PortalMaterial.GetTexture(MainTexId) != scope.Texture) m_PortalMaterial.SetTexture(MainTexId, scope.Texture);
        }

        void UpdateArm(HandInput hand)
        {
            var stick = hand.Thumbstick;
            float x = Response(stick.x), y = Response(stick.y);
            bool coarse = Mathf.Abs(stick.y) >= Mathf.Abs(stick.x);
            float v = coarse ? y : x;
            if (v == 0f) { m_StickHold = 0.0; return; }
            m_StickHold += Time.deltaTime;
            double accel = 1.0 + (Acceleration - 1.0) * Math.Min(1.0, m_StickHold / AccelerationSeconds);
            double mag = Math.Abs(v), sign = Math.Sign(v);
            if (coarse)
            {
                double rate = CoarseMinDegPerSec + (CoarseMaxDegPerSec - CoarseMinDegPerSec) * mag * mag;
                SetReading(ReadingDeg + sign * rate * accel * Time.deltaTime, ticks: false);
                m_LastMinute = WholeMinutes(ReadingDeg); // a free-swinging arm has no detents
            }
            else
            {
                double rate = FineMinArcminPerSec + (FineMaxArcminPerSec - FineMinArcminPerSec) * mag * mag * mag;
                SetReading(ReadingDeg + sign * rate * accel * Time.deltaTime / 60.0, ticks: true);
            }
        }

        // Deadzone, rescaled to 0..1 beyond it.
        static float Response(float axis)
        {
            float a = Mathf.Abs(axis);
            return a <= StickDeadzone ? 0f : Mathf.Sign(axis) * Mathf.Clamp01((a - StickDeadzone) / (1f - StickDeadzone));
        }

        void CycleShade(bool index)
        {
            if (index) IndexShade = (IndexShade + 1) % (m_IndexShades.Count + 1);
            else HorizonShade = (HorizonShade + 1) % (m_HorizonShades.Count + 1);
            InstrumentAudio.PlayIfAvailable(InstrumentSound.ShadeFlip, transform.position);
        }

        void AnimateShades()
        {
            float step = Time.deltaTime / 0.18f;
            for (int k = 0; k < m_IndexShades.Count; k++)
            {
                m_IndexShadeT[k] = Mathf.MoveTowards(m_IndexShadeT[k], k < IndexShade ? 1f : 0f, step);
                m_IndexShades[k].localRotation = Quaternion.AngleAxis(90f * KitInteraction.Ease(m_IndexShadeT[k]), Vector3.right);
            }
            for (int k = 0; k < m_HorizonShades.Count; k++)
            {
                m_HorizonShadeT[k] = Mathf.MoveTowards(m_HorizonShadeT[k], k < HorizonShade ? 1f : 0f, step);
                m_HorizonShades[k].localRotation = Quaternion.AngleAxis(-120f * KitInteraction.Ease(m_HorizonShadeT[k]), Vector3.right);
            }
        }

        void UpdateTarget()
        {
            var target = SkyTarget.None;
            var world = World.Instance;
            var scope = Scope;
            if (Held && world != null && world.Pick(IndexLineOfSight, scope != null ? scope.TrueFieldDeg * 0.5f : 3.5f, true, out var t))
                target = t;
            Target = target;
        }

        /// <summary>Marks a sight: the reading exactly as set, the chronometer time, the height of eye, the inferred body
        /// and, for the Sun and Moon, the inferred limb (<see cref="SightMark.InferLimb"/>).</summary>
        public void Mark()
        {
            var world = World.Instance;
            UpdateTarget();
            var target = Target;
            var mark = new SightMark(target, ReadingDeg, world != null ? world.ChronometerTime : DateTime.UtcNow,
                world != null ? world.HeightOfEyeM : 0.0, SightMark.InferLimb(target, ReadingDeg));
            MarkCount++;
            Body.Holder?.Pulse(0.2f, 0.03f);
            InstrumentAudio.PlayIfAvailable(InstrumentSound.Mark, m_Root.Rig.Head.position);
            SightMarked?.Invoke(mark);
        }

        // ------------------------------------------------------------------ late pose work

        void OnEnable() => Application.onBeforeRender += LatePose;
        void OnDisable() => Application.onBeforeRender -= LatePose;

        void LateUpdate() => LatePose();

        void LatePose()
        {
            if (Body == null) return;
            if (m_Debug == DebugMode.Held) { var p = DebugHeldPose(); Body.transform.SetPositionAndRotation(p.position, p.rotation); }
            if (m_AtEye)
            {
                var head = m_Root.Rig.Head;
                if (m_Debug == DebugMode.Eye) { var e = EyePose(); Body.transform.SetPositionAndRotation(e.position, e.rotation); }
                m_Portal.transform.localRotation = Quaternion.Inverse(head.rotation) * m_Telescope;
                if (m_PortalMaterial != null) m_PortalMaterial.SetMatrix(ViewRotationId, Matrix4x4.Rotate(Quaternion.Inverse(m_Telescope)));
            }
            bool low = Held && !m_AtEye;
            UpdateLines(low);
            UpdateMagnifier(low);
        }

        Pose EyePose()
        {
            var head = m_Root.Rig.Head;
            return new Pose(head.position + m_Telescope * new Vector3(0f, 0f, 0.012f), m_Telescope);
        }

        // Held up to read: frame roughly upright, scale side toward the eye, the arc and drum low in front of a standing
        // player's eye (BoatRoot (0, 1.6, 0) facing +Z), so screenshot cameras can move around it.
        Pose DebugHeldPose()
        {
            var boat = m_Root.BoatRoot;
            var eye = boat.TransformPoint(new Vector3(0f, 1.6f, 0f));
            var target = boat.TransformPoint(new Vector3(0f, 1.35f, 0.26f));
            var x = (target - eye).normalized;
            var y = Vector3.ProjectOnPlane(boat.up, x).normalized;
            var rot = Quaternion.LookRotation(Vector3.Cross(x, y), y);
            var arcMiddle = new Vector3(LimbX, PivotY - 0.15f, PivotZ);
            return new Pose(target - rot * arcMiddle, rot);
        }

        void UpdateLines(bool on)
        {
            if (m_DirectLine == null) return;
            m_DirectLine.enabled = m_IndexLine.enabled = on;
            if (!on) return;
            const float length = 25f;
            var d = Body.transform.forward;
            m_DirectLine.SetPosition(0, m_HorizonMirror.position);
            m_DirectLine.SetPosition(1, m_HorizonMirror.position + d * length);
            var i = IndexLineOfSight;
            m_IndexLine.SetPosition(0, m_IndexMirror.position);
            m_IndexLine.SetPosition(1, m_IndexMirror.position + i * length);
        }

        void UpdateMagnifier(bool on)
        {
            if (m_MagnifierCamera == null || m_LensMaterial == null) return;
            var eye = m_Root.Rig.Head.position;
            var lens = m_Lens.position;
            var target = m_Drum.parent.TransformPoint(OnCylinder(DrumRadius, MagnifierAngleDeg, MagnifierZ));
            float lensDist = Vector3.Distance(eye, lens), targetDist = Vector3.Distance(eye, target);
            on &= lensDist > 0.08f;
            m_MagnifierCamera.enabled = on;
            m_LensView.enabled = on && m_ModelVisible;
            if (!on) return;
            var up = m_Root.Rig.Head.up;
            m_MagnifierCamera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation((target - eye) / targetDist, up));
            float tanHalf = MagnifierField / targetDist;
            m_MagnifierCamera.fieldOfView = 2f * Mathf.Atan(tanHalf) * Mathf.Rad2Deg;
            m_MagnifierCamera.aspect = 1f;
            m_MagnifierCamera.nearClipPlane = targetDist - 0.012f;
            m_MagnifierCamera.farClipPlane = targetDist + 0.05f;
            // The glass, seen from the eye, spans tan = LensRadius / lensDist; map that onto the field (with a margin).
            var lensFrame = Quaternion.LookRotation((lens - eye) / lensDist, up);
            m_LensMaterial.SetMatrix(ViewRotationId, Matrix4x4.Rotate(Quaternion.Inverse(lensFrame)));
            m_LensMaterial.SetFloat(ScaleId, 0.5f / (1.04f * LensRadius / lensDist));
        }

        bool m_ModelVisible = true;

        void SetModelVisible(bool visible)
        {
            m_ModelVisible = visible;
            foreach (var r in m_ModelRenderers) if (r != null) r.enabled = visible;
        }

        // ------------------------------------------------------------------ debug

        void OnHookChanged(string key, string value)
        {
            if (string.Equals(key, KeyReading, StringComparison.OrdinalIgnoreCase)) SetReading(DebugHooks.GetDouble(KeyReading, ReadingDeg));
            else if (string.Equals(key, KeyMode, StringComparison.OrdinalIgnoreCase)) ApplyDebugMode(value);
        }

        void ApplyDebugMode(string value)
        {
            var mode = (value ?? "").Trim().ToLowerInvariant() switch
            {
                "held" => DebugMode.Held,
                "eye" => DebugMode.Eye,
                _ => DebugMode.None,
            };
            if (mode == m_Debug) return;
            Unseat();
            m_Debug = mode;
            if (mode == DebugMode.Eye) Seat(null);
            if (mode == DebugMode.None && Body != null && !Body.IsHeld)
            {
                var home = Body.HomeWorldPose;
                Body.transform.SetPositionAndRotation(home.position, home.rotation);
            }
        }

        void OnDestroy()
        {
            DebugHooks.Changed -= OnHookChanged;
            if (m_Portal != null) Destroy(m_Portal);
            if (m_MagnifierTexture != null) { m_MagnifierTexture.Release(); Destroy(m_MagnifierTexture); }
            if (m_LensMaterial != null) Destroy(m_LensMaterial);
            if (m_PortalMaterial != null) Destroy(m_PortalMaterial);
        }
    }
}
