using System.Collections;
using System.Collections.Generic;
using Landfall.Common;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR;

namespace Landfall.Sky
{
    /// <summary>
    /// Root of the sky: atmosphere, sea and horizon, stars, Sun, Moon and planets, the sextant scope image, and
    /// the lighting published for solid objects. Creates World first. Each frame in LateUpdate it reads one
    /// SkyInputs, publishes it to the sky shaders and hands it to every part. The inputs come from World
    /// (WorldSkySource) unless a sky.* debug key is set, when SkyDebugSource poses the sky instead.
    /// </summary>
    public sealed class SkyRoot : MonoBehaviour
    {
        // Kept for SceneBuilder (edit-time camera and ambient colours) and for the stand-in deck, which stays
        // until the instruments team's boat replaces it.
        public const string DeckMaterialPath = "LandfallPlaceholder/Deck";
        public static readonly Color PlaceholderSkyColor = new Color(0.53f, 0.70f, 0.88f);
        public static readonly Color PlaceholderAmbientColor = new Color(0.55f, 0.60f, 0.68f);
        public const float DeckWidth = 3f;   // X
        public const float DeckLength = 4f;  // Z
        public const float DeckThickness = 0.1f;

        /// <summary>XR eye texture scale. With 4x MSAA this takes the Quest 3 from about 25 to about 30 px/deg.</summary>
        public const float EyeTextureScale = 1.2f;

        /// <summary>Fixed foveation, XRDisplaySubsystem.foveatedRenderingLevel (0 off .. 1 high). Low: the sky is
        /// full of point sources out to the edge of the view, and stronger levels make edge stars shimmer.</summary>
        public const float FoveationLevel = 0.25f;

        public static SkyRoot Instance { get; private set; }

        public Rig Rig { get; private set; }
        public World World { get; private set; }

        /// <summary>The sextant scope image; driven by instruments.</summary>
        public IScopeOptics Scope { get; private set; }

        internal SkyInputs Inputs;
        internal ISkyInputSource Source;
        ISkyInputSource m_WorldSource, m_DebugSource;

        readonly List<ISkyPart> m_Parts = new List<ISkyPart>();
        readonly Dictionary<Camera, SkyCameraParams> m_CameraParams = new Dictionary<Camera, SkyCameraParams>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Instance = null;

        public static SkyRoot Install(Rig rig)
        {
            var world = World.Create(rig);
            var go = new GameObject("Sky");
            var root = go.AddComponent<SkyRoot>();
            Instance = root;
            root.Rig = rig;
            root.World = world;
            root.m_WorldSource = new WorldSkySource(world);
            root.m_DebugSource = new SkyDebugSource(world);
            root.ChooseSource();
            DebugHooks.Changed += root.OnHookChanged;
            root.BuildDeckStandIn();

            var scope = go.AddComponent<ScopeOptics>();
            root.Scope = scope;
            root.m_Parts.Add(new BackgroundRenderer());
            root.m_Parts.Add(new BodyRenderer());
            root.m_Parts.Add(new StarRenderer());
            root.m_Parts.Add(scope);
            foreach (var p in root.m_Parts) p.Install(root);
            root.Publish();
            return root;
        }

        /// <summary>Optics for one camera (scope cameras). Cameras without an entry render as the naked eye.</summary>
        internal void SetCameraParams(Camera cam, in SkyCameraParams p) => m_CameraParams[cam] = p;
        internal void ClearCameraParams(Camera cam) => m_CameraParams.Remove(cam);

        /// <summary>Makes a child object on the sky layer that is never culled and casts no shadows.</summary>
        internal MeshRenderer CreateRenderer(string name, Mesh mesh, Material material)
        {
            var go = new GameObject(name) { layer = SkyLayout.Layer };
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            r.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            r.allowOcclusionWhenDynamic = false;
            return r;
        }

        void OnEnable() => RenderPipelineManager.beginCameraRendering += OnBeginCamera;
        void OnDisable() => RenderPipelineManager.beginCameraRendering -= OnBeginCamera;

        void OnDestroy()
        {
            DebugHooks.Changed -= OnHookChanged;
            if (Instance == this) Instance = null;
        }

        void OnHookChanged(string key, string value)
        {
            if (key.StartsWith(SkyDebugSource.KeyPrefix, System.StringComparison.OrdinalIgnoreCase)) ChooseSource();
        }

        void ChooseSource()
        {
            bool debug = false;
            foreach (var key in DebugHooks.All.Keys)
                if (key.StartsWith(SkyDebugSource.KeyPrefix, System.StringComparison.OrdinalIgnoreCase)) { debug = true; break; }
            Source = debug ? m_DebugSource : m_WorldSource;
        }

        IEnumerator Start()
        {
            yield return null; // after Bootstrap.Start has configured the display
            var displays = new List<XRDisplaySubsystem>();
            SubsystemManager.GetSubsystems(displays);
            foreach (var d in displays)
            {
                if (!d.running) continue;
                XRSettings.eyeTextureResolutionScale = EyeTextureScale;
                d.foveatedRenderingLevel = FoveationLevel;
            }
        }

        void LateUpdate() => Publish();

        void Publish()
        {
            Inputs = Source.Read();
            SkyExposure.Resolve(ref Inputs);
            SkyGlobals.Push(in Inputs);
            SkyGlobals.PushCamera(SkyCameraParams.NakedEye);
            for (int i = 0; i < m_Parts.Count; i++) m_Parts[i].Apply(in Inputs);
        }

        void OnBeginCamera(ScriptableRenderContext context, Camera cam) =>
            SkyGlobals.PushCamera(m_CameraParams.TryGetValue(cam, out var p) ? p : SkyCameraParams.NakedEye);

        void BuildDeckStandIn()
        {
            var deck = GameObject.CreatePrimitive(PrimitiveType.Cube);
            deck.name = "Deck (placeholder)";
            deck.transform.SetParent(transform, false);
            deck.transform.localPosition = new Vector3(0f, -DeckThickness * 0.5f, 0f);
            deck.transform.localScale = new Vector3(DeckWidth, DeckThickness, DeckLength);
            var m = Resources.Load<Material>(DeckMaterialPath);
            if (m == null) Debug.LogError($"SkyRoot: material Resources/{DeckMaterialPath} is missing; run Landfall.Editor.ProjectSetup.Apply.");
            deck.GetComponent<Renderer>().sharedMaterial = m;
        }
    }
}
