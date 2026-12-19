using System;
using System.Globalization;
using Landfall.Common;
using UnityEngine;
using UnityEngine.Rendering;
using TrackedPoseDriver = UnityEngine.InputSystem.XR.TrackedPoseDriver;

namespace Landfall.Play
{
    /// <summary>
    /// Instruments-team debug keys (DebugHooks), for screenshots and tests. Values separate components with '/'
    /// because ';', ',' and spaces separate hooks.
    /// <list type="bullet">
    /// <item><c>cam.pos=x/y/z</c>: head camera position in BoatRoot space (metres). Disables the head's
    /// TrackedPoseDriver; tools/shot.sh's harness honours it too.</item>
    /// <item><c>cam.look=x/y/z</c>: point the head camera looks at, BoatRoot space (default: 1 m ahead along +Z).</item>
    /// <item><c>kit.bench=1</c>: build the <see cref="MaterialBench"/> test fixture on the chart table.</item>
    /// <item><c>kit.light=noon|dusk|night</c>: TEST ONLY. Overrides the placeholder main light, RenderSettings
    /// ambient (Trilight) and camera clear colour once at start, and turns the red lamp on for night. Do not
    /// use once the sky team drives lighting; it would fight them.</item>
    /// <item><c>kit.lamp=on|off</c>: TEST ONLY. Forces the red chart lamp (test position above the table).</item>
    /// </list>
    /// </summary>
    public sealed class KitDebug : MonoBehaviour
    {
        public const string KeyCameraPosition = "cam.pos";
        public const string KeyCameraLook = "cam.look";
        public const string KeyBench = "kit.bench";
        public const string KeyLight = "kit.light";
        public const string KeyLamp = "kit.lamp";

        /// <summary>Test lamp position (BoatRoot space) used by kit.light and kit.lamp: above the table, a little
        /// forward of the player, where a chart lamp on a bracket would hang.</summary>
        public static readonly Vector3 TestLampPosition = new Vector3(-0.05f, 1.32f, 0.78f);
        public static readonly Color TestLampColor = new Color(1f, 0.10f, 0.04f);

        InstrumentsRoot m_Root;

        internal static KitDebug Install(InstrumentsRoot root)
        {
            var d = root.gameObject.AddComponent<KitDebug>();
            d.m_Root = root;
            if (DebugHooks.GetBool(KeyBench)) MaterialBench.Build(root.BoatRoot);
            return d;
        }

        void OnEnable() => Application.onBeforeRender += ApplyCamera;
        void OnDisable() => Application.onBeforeRender -= ApplyCamera;

        void Start() => ApplyLight();

        void LateUpdate() => ApplyCamera();

        /// <summary>The head pose requested by cam.pos / cam.look in world space; false when cam.pos is not set or the
        /// value does not parse. Used by the screenshot harness so its own pose does not win.</summary>
        public static bool TryGetCameraPose(out Vector3 position, out Quaternion rotation)
        {
            position = default;
            rotation = Quaternion.identity;
            var root = InstrumentsRoot.Instance;
            if (root == null || !TryGetVector(KeyCameraPosition, out var pos)) return false;
            var look = TryGetVector(KeyCameraLook, out var l) ? l : pos + Vector3.forward;
            var boat = root.BoatRoot;
            position = boat.TransformPoint(pos);
            var dir = boat.TransformPoint(look) - position;
            if (dir.sqrMagnitude < 1e-10f) dir = boat.forward;
            rotation = Quaternion.LookRotation(dir.normalized, boat.up);
            return true;
        }

        /// <summary>Parses "x/y/z" (invariant culture) from a DebugHooks key.</summary>
        public static bool TryGetVector(string key, out Vector3 v)
        {
            v = default;
            if (!DebugHooks.TryGet(key, out var s) || string.IsNullOrEmpty(s)) return false;
            var parts = s.Split('/');
            if (parts.Length != 3) return false;
            var f = new float[3];
            for (int i = 0; i < 3; i++)
                if (!float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out f[i])) return false;
            v = new Vector3(f[0], f[1], f[2]);
            return true;
        }

        void ApplyCamera()
        {
            if (m_Root == null || !TryGetCameraPose(out var p, out var r)) return;
            var head = m_Root.Rig.HeadCamera;
            foreach (var driver in head.GetComponents<TrackedPoseDriver>())
                if (driver.enabled) driver.enabled = false;
            head.transform.SetPositionAndRotation(p, r);
        }

        void ApplyLight()
        {
            var preset = DebugHooks.Get(KeyLight);
            if (!string.IsNullOrEmpty(preset)) ApplyLightPreset(preset.Trim().ToLowerInvariant());
            if (DebugHooks.TryGet(KeyLamp, out _))
            {
                if (DebugHooks.GetBool(KeyLamp)) TestLampOn();
                else InstrumentLighting.SetLampOff();
            }
        }

        void TestLampOn() =>
            InstrumentLighting.SetLamp(m_Root.BoatRoot.TransformPoint(TestLampPosition), TestLampColor, 0.10f, 1.6f);

        // TEST ONLY lighting, standing in for the sky team's until it exists. Colours are sRGB.
        void ApplyLightPreset(string preset)
        {
            Light sun = null;
            foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (l.type == LightType.Directional) { sun = l; break; }
            Color sky, equator, ground, clear, lightColor;
            float intensity;
            Vector3 euler; // light rotation: x = elevation of the light's travel, y = azimuth it travels toward
            bool lamp;
            switch (preset)
            {
                case "noon":
                    sky = new Color(0.50f, 0.62f, 0.80f); equator = new Color(0.62f, 0.66f, 0.70f); ground = new Color(0.28f, 0.27f, 0.25f);
                    clear = new Color(0.45f, 0.62f, 0.86f); lightColor = new Color(1f, 0.97f, 0.92f); intensity = 1.05f;
                    euler = new Vector3(55f, 30f, 0f); lamp = false;
                    break;
                case "dusk":
                    sky = new Color(0.14f, 0.17f, 0.30f); equator = new Color(0.24f, 0.18f, 0.18f); ground = new Color(0.05f, 0.05f, 0.06f);
                    clear = new Color(0.16f, 0.17f, 0.30f); lightColor = new Color(1f, 0.58f, 0.36f); intensity = 0.25f;
                    euler = new Vector3(4f, 60f, 0f); lamp = false;
                    break;
                case "night":
                    sky = new Color(0.016f, 0.020f, 0.034f); equator = new Color(0.012f, 0.014f, 0.022f); ground = new Color(0.004f, 0.004f, 0.005f);
                    clear = new Color(0.008f, 0.010f, 0.018f); lightColor = new Color(0.7f, 0.8f, 1f); intensity = 0f;
                    euler = new Vector3(40f, 200f, 0f); lamp = true;
                    break;
                default:
                    Debug.LogWarning($"KitDebug: {KeyLight}='{preset}' is not noon, dusk or night; ignored.");
                    return;
            }
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = sky;
            RenderSettings.ambientEquatorColor = equator;
            RenderSettings.ambientGroundColor = ground;
            RenderSettings.ambientIntensity = 1f;
            m_Root.Rig.HeadCamera.backgroundColor = clear;
            if (sun != null)
            {
                sun.transform.rotation = Quaternion.Euler(euler);
                sun.color = lightColor;
                sun.intensity = intensity;
                sun.enabled = intensity > 0f;
            }
            if (lamp) TestLampOn(); else InstrumentLighting.SetLampOff();
        }
    }
}
