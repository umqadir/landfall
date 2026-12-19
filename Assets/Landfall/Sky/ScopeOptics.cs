using Landfall.Common;
using Landfall.Core;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Landfall.Sky
{
    /// <summary>
    /// Sextant scope image. Two cameras under the Sky root render only the sky layer, each into its own
    /// square render texture: the direct view along the telescope and the reflected view, which is the direct view
    /// rotated about the frame normal by the optical angle (ScopeMath.Reflected). A composite adds them as light
    /// (out = 1 - (1 - direct)(1 - reflected), exact under SkyTone) inside a circular field stop into Texture.
    /// Image up = telescope +Y, right = telescope +X; uv (0,0) is the bottom left as usual for Unity textures.
    /// The cameras run only while active. Debug keys (scope=on and scope.*) take over the interface while scope=on.
    /// </summary>
    sealed class ScopeOptics : MonoBehaviour, IScopeOptics, ISkyPart
    {
        public const int Resolution = 1024;
        public const float FieldDeg = 7f;
        const float NearClip = 0.5f;
        const float FarClip = 5000f;
        const float FieldStopEdgePx = 1.5f;
        const int DirectDepth = -101, ReflectedDepth = -100;  // render before the head camera, direct first

        // Debug keys.
        const string KeyOn = "scope", KeyYaw = "scope.yaw", KeyPitch = "scope.pitch", KeyRoll = "scope.roll",
            KeyAngle = "scope.angle", KeyShade = "scope.shade", KeyHorizonShade = "scope.hshade",
            KeyPng = "scope.png", KeyView = "scope.view", KeySize = "scope.res";
        const int PngAfterFrames = 5;
        const float ViewDiscDeg = 35f, ViewDiscDistance = 1f;

        static readonly int DirectId = Shader.PropertyToID("_ScopeDirect");
        static readonly int ReflectedId = Shader.PropertyToID("_ScopeReflected");
        static readonly int StopId = Shader.PropertyToID("_ScopeStop");
        static readonly int ViewTexId = Shader.PropertyToID("_ScopeTex");

        SkyRoot m_Root;
        RenderTexture m_Texture, m_DirectRT, m_ReflectedRT;
        Camera m_Direct, m_Reflected;
        Material m_Composite, m_ViewMaterial;
        CommandBuffer m_Cmd;
        int m_DirectFrame = -1, m_ReflectedFrame = -1, m_CompositeFrame = -1, m_Composites;
        bool m_CamerasOn;

        Vec3d m_Right = new Vec3d(1, 0, 0), m_Up = new Vec3d(0, 1, 0), m_Forward = new Vec3d(0, 0, 1);

        // Debug state, re-read only when a key changes.
        bool m_DebugOn, m_DebugView, m_DebugDirty = true;
        double m_DebugYaw, m_DebugPitch, m_DebugRoll, m_DebugAngle;
        int m_DebugShade, m_DebugHorizonShade;
        string m_PngName;
        bool m_PngWritten;
        GameObject m_ViewDisc;
        Mesh m_ViewMesh;

        public bool Active { get; private set; }
        public Vector3 EyePosition { get; private set; }
        public Quaternion Telescope { get; private set; } = Quaternion.identity;
        public double OpticalAngleDeg { get; private set; }
        public int IndexShade { get; private set; }
        public int HorizonShade { get; private set; }

        public Texture Texture => m_Texture;

        // Texture size in pixels: Resolution, or the scope.res key (renders such as a full-frame trailer cut).
        int m_Size = Resolution;
        public float TrueFieldDeg => FieldDeg;

        /// <summary>Composites done since start (tests and scope.png wait on it).</summary>
        internal int CompositeCount => m_Composites;
        internal Camera DirectCamera => m_Direct;
        internal Camera ReflectedCamera => m_Reflected;

        void Awake()
        {
            m_Size = Mathf.Clamp((int)DebugHooks.GetDouble(KeySize, Resolution), 256, 4096);
            m_Texture = NewTarget("Scope", 0);
            var prev = RenderTexture.active;
            RenderTexture.active = m_Texture;
            GL.Clear(false, true, Color.black);
            RenderTexture.active = prev;
        }

        public void Install(SkyRoot root)
        {
            m_Root = root;
            m_DirectRT = NewTarget("Scope direct", 16);
            m_ReflectedRT = NewTarget("Scope reflected", 16);
            m_Direct = NewCamera("Scope direct camera", m_DirectRT, DirectDepth);
            m_Reflected = NewCamera("Scope reflected camera", m_ReflectedRT, ReflectedDepth);

            var shader = SkyLayout.LoadShader("ScopeComposite");
            m_Composite = new Material(shader) { name = "Scope composite" };
            m_Composite.SetTexture(DirectId, m_DirectRT);
            m_Composite.SetTexture(ReflectedId, m_ReflectedRT);
            m_Composite.SetVector(StopId, new Vector4(0.5f * m_Size, 0.5f * m_Size, 1f / FieldStopEdgePx, 0f));
            m_ViewMaterial = new Material(shader) { name = "Scope view" };
            m_ViewMaterial.SetTexture(ViewTexId, m_Texture);

            m_Cmd = new CommandBuffer { name = "Scope composite" };
            m_Cmd.SetRenderTarget(m_Texture, RenderBufferLoadAction.DontCare, RenderBufferStoreAction.Store);
            m_Cmd.DrawProcedural(Matrix4x4.identity, m_Composite, 0, MeshTopology.Triangles, 3);

            ApplyShades();
            DebugHooks.Changed += OnDebugChanged;
            RenderPipelineManager.endCameraRendering += OnEndCamera;
            SetActive(Active);
        }

        void OnDestroy()
        {
            DebugHooks.Changed -= OnDebugChanged;
            RenderPipelineManager.endCameraRendering -= OnEndCamera;
            if (m_Root != null)
            {
                if (m_Direct != null) m_Root.ClearCameraParams(m_Direct);
                if (m_Reflected != null) m_Root.ClearCameraParams(m_Reflected);
            }
            if (m_Direct != null) m_Direct.targetTexture = null;
            if (m_Reflected != null) m_Reflected.targetTexture = null;
            Release(ref m_Texture);
            Release(ref m_DirectRT);
            Release(ref m_ReflectedRT);
            m_Cmd?.Release();
            m_Cmd = null;
            if (m_Composite != null) Destroy(m_Composite);
            if (m_ViewMaterial != null) Destroy(m_ViewMaterial);
            if (m_ViewDisc != null) Destroy(m_ViewDisc);
            if (m_ViewMesh != null) Destroy(m_ViewMesh);
        }

        // ---------------------------------------------------------------- IScopeOptics

        public void SetActive(bool on)
        {
            Active = on;
            if (m_Direct == null || on == m_CamerasOn) return;
            m_CamerasOn = on;
            m_Direct.enabled = on;
            m_Reflected.enabled = on;
            if (on) UpdateCameras();
        }

        public void SetPose(Vector3 eyePosition, Quaternion telescope)
        {
            EyePosition = eyePosition;
            Telescope = telescope;
            ScopeMath.Basis(telescope, out m_Right, out m_Up, out m_Forward);
            UpdateCameras();
        }

        public void SetAngle(double opticalAngleDeg)
        {
            OpticalAngleDeg = opticalAngleDeg;
            UpdateCameras();
        }

        public void SetShades(int indexShade, int horizonShade)
        {
            IndexShade = Mathf.Clamp(indexShade, 0, ScopeShades.IndexShadeCount - 1);
            HorizonShade = Mathf.Clamp(horizonShade, 0, ScopeShades.HorizonShadeCount - 1);
            ApplyShades();
        }

        // ---------------------------------------------------------------- per frame

        public void Apply(in SkyInputs inputs)
        {
            if (m_DebugDirty) ReadDebugKeys();
            if (m_DebugOn) DriveFromDebugKeys();
#if UNITY_EDITOR
            if (m_PngName != null && !m_PngWritten && m_DebugOn && m_Composites >= PngAfterFrames) WritePng();
#endif
        }

        // Camera poses are set whenever the pose or angle changes, so a caller's SetPose in any Update or LateUpdate
        // reaches this frame's render.
        void UpdateCameras()
        {
            if (!m_CamerasOn) return;
            m_Direct.transform.SetPositionAndRotation(EyePosition, ScopeMath.Rotation(m_Up, m_Forward));
            m_Direct.worldToCameraMatrix = ScopeMath.WorldToCamera(m_Right, m_Up, m_Forward, EyePosition);

            ScopeMath.Reflected(OpticalAngleDeg, m_Right, m_Up, m_Forward, out var rr, out var ru, out var rf);
            m_Reflected.transform.SetPositionAndRotation(EyePosition, ScopeMath.Rotation(ru, rf));
            m_Reflected.worldToCameraMatrix = ScopeMath.WorldToCamera(rr, ru, rf, EyePosition);
        }

        void OnEndCamera(ScriptableRenderContext context, Camera cam)
        {
            if (cam == m_Direct) m_DirectFrame = Time.frameCount;
            else if (cam == m_Reflected) m_ReflectedFrame = Time.frameCount;
            else return;
            // Composite once both paths have rendered this frame, before the head camera (higher depth) draws.
            int f = Time.frameCount;
            if (m_DirectFrame != f || m_ReflectedFrame != f || m_CompositeFrame == f) return;
            m_CompositeFrame = f;
            context.ExecuteCommandBuffer(m_Cmd);
            context.Submit();
            m_Composites++;
        }

        void ApplyShades()
        {
            if (m_Root == null) return;
            m_Root.SetCameraParams(m_Direct, ScopeMath.PathParams(ScopeShades.HorizonDensity(HorizonShade)));
            m_Root.SetCameraParams(m_Reflected, ScopeMath.PathParams(ScopeShades.IndexDensity(IndexShade)));
        }

        // ---------------------------------------------------------------- debug keys

        void OnDebugChanged(string key, string value)
        {
            if (key != null && key.StartsWith(KeyOn, System.StringComparison.OrdinalIgnoreCase)) m_DebugDirty = true;
        }

        void ReadDebugKeys()
        {
            m_DebugDirty = false;
            bool wasOn = m_DebugOn;
            m_DebugOn = DebugHooks.GetBool(KeyOn);
            m_DebugYaw = DebugHooks.GetDouble(KeyYaw, 0.0);
            m_DebugPitch = DebugHooks.GetDouble(KeyPitch, 0.0);
            m_DebugRoll = DebugHooks.GetDouble(KeyRoll, 0.0);
            m_DebugAngle = DebugHooks.GetDouble(KeyAngle, 0.0);
            m_DebugShade = (int)DebugHooks.GetDouble(KeyShade, 0.0);
            m_DebugHorizonShade = (int)DebugHooks.GetDouble(KeyHorizonShade, 0.0);
            string png = DebugHooks.Get(KeyPng);
            if (png != m_PngName) { m_PngName = png; m_PngWritten = false; }
            m_DebugView = DebugHooks.GetBool(KeyView);
            if (m_DebugOn) SetShades(m_DebugShade, m_DebugHorizonShade);
            else if (wasOn) SetActive(false);
            ShowViewDisc(m_DebugOn && m_DebugView);
        }

        void DriveFromDebugKeys()
        {
            Rig rig = m_Root != null ? m_Root.Rig : null;
            EyePosition = rig != null ? rig.Head.position : Vector3.zero;
            ScopeMath.Basis(m_DebugYaw, m_DebugPitch, m_DebugRoll, out m_Right, out m_Up, out m_Forward);
            Telescope = ScopeMath.Rotation(m_Up, m_Forward);
            OpticalAngleDeg = m_DebugAngle;
            SetActive(true);
            UpdateCameras();
        }

        // A head-locked disc about 35 degrees across showing Texture: a debug stand-in for the instruments' portal.
        void ShowViewDisc(bool show)
        {
            if (show && m_ViewDisc == null)
            {
                Rig rig = m_Root != null ? m_Root.Rig : null;
                if (rig == null) return;
                float size = 2f * ViewDiscDistance * Mathf.Tan(0.5f * ViewDiscDeg * Mathf.Deg2Rad);
                var mesh = m_ViewMesh = new Mesh { name = "Scope view disc" };
                mesh.vertices = new[]
                {
                    new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f),
                    new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f),
                };
                mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
                mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
                mesh.RecalculateBounds();
                m_ViewDisc = new GameObject("Scope view (debug)");
                m_ViewDisc.transform.SetParent(rig.Head, false);
                m_ViewDisc.transform.localPosition = new Vector3(0f, 0f, ViewDiscDistance);
                m_ViewDisc.transform.localScale = new Vector3(size, size, 1f);
                m_ViewDisc.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = m_ViewDisc.AddComponent<MeshRenderer>();
                r.sharedMaterial = m_ViewMaterial;
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
                r.lightProbeUsage = LightProbeUsage.Off;
                r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            }
            if (m_ViewDisc != null) m_ViewDisc.SetActive(show);
        }

#if UNITY_EDITOR
        void WritePng()
        {
            m_PngWritten = true;
            string root = System.IO.Path.GetDirectoryName(Application.dataPath);
            string path = System.IO.Path.Combine(root, "artifacts", "shots", m_PngName + ".png");
            var tex = new Texture2D(m_Size, m_Size, TextureFormat.RGBA32, false, false);
            var prev = RenderTexture.active;
            RenderTexture.active = m_Texture;
            tex.ReadPixels(new Rect(0, 0, m_Size, m_Size), 0, 0, false);
            tex.Apply(false);
            RenderTexture.active = prev;
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
            System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
            Destroy(tex);
            Debug.Log("[Landfall] Scope image written to " + path);
        }
#endif

        // ---------------------------------------------------------------- setup

        RenderTexture NewTarget(string name, int depthBits)
        {
            var desc = new RenderTextureDescriptor(m_Size, m_Size, GraphicsFormat.R8G8B8A8_SRGB, depthBits)
            {
                msaaSamples = 1,
                useMipMap = false,
                autoGenerateMips = false,
            };
            var rt = new RenderTexture(desc) { name = name, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            rt.Create();
            return rt;
        }

        Camera NewCamera(string name, RenderTexture target, int depth)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var cam = go.AddComponent<Camera>();
            cam.enabled = false;
            cam.cullingMask = SkyLayout.LayerMask;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.depth = depth;
            cam.targetTexture = target;
            cam.allowHDR = false;
            cam.allowMSAA = false;
            cam.allowDynamicResolution = false;
            cam.useOcclusionCulling = false;
            cam.nearClipPlane = NearClip;
            cam.farClipPlane = FarClip;
            cam.fieldOfView = FieldDeg;
            cam.aspect = 1f;
            cam.projectionMatrix = Matrix4x4.Perspective(FieldDeg, 1f, NearClip, FarClip);

            var data = go.AddComponent<UniversalAdditionalCameraData>();
            data.renderType = CameraRenderType.Base;
            data.renderPostProcessing = false;
            data.antialiasing = AntialiasingMode.None;
            data.renderShadows = false;
            data.requiresColorOption = CameraOverrideOption.Off;
            data.requiresDepthOption = CameraOverrideOption.Off;
            data.stopNaN = false;
            data.dithering = false;
            data.allowXRRendering = false;
            data.volumeLayerMask = 0;
            return cam;
        }

        static void Release(ref RenderTexture rt)
        {
            if (rt == null) return;
            rt.Release();
            Destroy(rt);
            rt = null;
        }
    }
}
