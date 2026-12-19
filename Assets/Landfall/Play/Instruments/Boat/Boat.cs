using Landfall.Common;
using UnityEngine;
using UnityEngine.Rendering;

namespace Landfall.Play
{
    /// <summary>
    /// The boat the player stands on: the afterdeck of a small wooden yacht with the chart table, built by
    /// tools/art/boat.py into <c>Resources/Instruments/Models/Boat.fbx</c> and placed under <c>World.BoatRoot</c>
    /// (P2.1: deck floor y = 0, player at the origin facing +Z, the stern). Its materials are the shared instrument
    /// materials, lit by RenderSettings ambient and the main directional light; no real-time shadows (the model carries
    /// baked vertex AO). The boat owns the red chart lamp: it fades in as the Sun goes well below the horizon and lights a
    /// soft pool on the table through <see cref="InstrumentLighting"/>. The water against the hull is the Kit's water bed
    /// (<see cref="InstrumentAudio.StartWaterBed"/>, started by InstrumentsRoot).
    /// </summary>
    public sealed class Boat : MonoBehaviour
    {
        public const string ModelResource = "Instruments/Models/Boat";

        /// <summary>Lamp colour (sRGB) and irradiance at 1 m when fully on; range where its light reaches zero. Deep red
        /// and dim: enough to read the slips and find the instruments, not enough to spoil dark-adapted eyes.</summary>
        public static readonly Color LampColor = new Color(1f, 0.16f, 0.06f);
        public const float LampIntensity = 0.05f;
        public const float LampRange = 1.8f;

        /// <summary>The analytic light stands in for the lamp's pool: it sits this far behind the bulb along the
        /// shade's axis and this far above it, so the pool spreads over the table instead of grazing it from the low
        /// gooseneck (a soft reflector lamp, not a bare bulb).</summary>
        public const float LampSourceSetBack = 0.10f, LampSourceRaise = 0.15f;

        /// <summary>The pool: a soft-edged cone centred on this point of the table (BoatRoot space), full strength out to
        /// <see cref="LampConeInnerDeg"/> from its axis and gone by <see cref="LampConeOuterDeg"/>. It covers the slips,
        /// the sheet and the instrument corner and leaves the globe's side of the table, the deck and the rail dark.</summary>
        public static readonly Vector3 LampAimPoint = new Vector3(0.08f, 0.92f, 0.55f);
        public const float LampConeInnerDeg = 22f, LampConeOuterDeg = 50f;

        /// <summary>Radius round <see cref="LampAimPoint"/> over which the pool's bounce lights the instruments (metres).</summary>
        public const float LampBounceRadius = 0.75f;

        /// <summary>Sun altitudes (true, degrees) at which the lamp starts to come on and is fully on: off through civil
        /// and most of nautical twilight, on once it is properly dark.</summary>
        public const float LampStartSunAltDeg = -8f, LampFullSunAltDeg = -15f;

        public const float LampFadeSeconds = 3f;

        /// <summary>Lens glow when fully on, as a fraction of the LampRed material's emission: a dim ember, not a beacon.</summary>
        public const float LampLensGlow = 0.35f;

        public static Boat Instance { get; private set; }

        /// <summary>The chart table group (BoatRoot-aligned, at the BoatRoot origin).</summary>
        public Transform Table { get; private set; }

        /// <summary>The chart lamp's bulb, inside the shade.</summary>
        public Transform LampBulb { get; private set; }

        /// <summary>Centre of the chart-table top, (0, 0.92, 0.60) in BoatRoot space.</summary>
        public Transform TableTopCentre { get; private set; }

        /// <summary>Lamp level 0..1 (light and lens glow).</summary>
        public float LampLevel { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Instance = null;

        public static Boat Install(InstrumentsRoot root)
        {
            var prefab = Resources.Load<GameObject>(ModelResource);
            if (prefab == null)
            {
                Debug.LogError($"Boat: Resources/{ModelResource}.fbx is missing; run tools/art/build.sh boat.");
                return null;
            }
            var go = Instantiate(prefab, World.Instance.BoatRoot, false);
            go.name = "Boat";
            var boat = go.AddComponent<Boat>();
            Instance = boat;
            foreach (var t in go.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "Table") boat.Table = t;
                else if (t.name == "LampLight") boat.LampBulb = t;
                else if (t.name == "TableTopCentre") boat.TableTopCentre = t;
            }
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
                r.lightProbeUsage = LightProbeUsage.Off;
                r.reflectionProbeUsage = ReflectionProbeUsage.Off;
                r.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            }
            boat.LampLevel = LampTarget(out boat.m_LampPrimed);
            boat.ApplyLamp();
            return boat;
        }

        bool m_LampPrimed;

        void LateUpdate()
        {
            // The first frame with a sky starts the lamp where it belongs; after that it fades.
            float target = LampTarget(out bool known);
            LampLevel = m_LampPrimed ? Mathf.MoveTowards(LampLevel, target, Time.deltaTime / LampFadeSeconds) : target;
            m_LampPrimed |= known;
            ApplyLamp();
        }

        void OnDestroy()
        {
            if (Instance != this) return;
            Instance = null;
            InstrumentLighting.SetLampOff();
        }

        static float LampTarget(out bool known)
        {
            var w = World.Instance;
            known = w != null && w.Frame != null;
            if (!known) return 0f;
            float t = Mathf.InverseLerp(LampStartSunAltDeg, LampFullSunAltDeg, (float)w.Frame.SunAltTrueDeg);
            return t * t * (3f - 2f * t);
        }

        void ApplyLamp()
        {
            if (LampLevel <= 0f)
            {
                if (InstrumentLighting.LampOn) InstrumentLighting.SetLampOff();
                return;
            }
            var bulb = LampBulb.position;
            var axis = (TableTopCentre.position - bulb).normalized;
            var source = bulb - axis * LampSourceSetBack + LampBulb.up * LampSourceRaise;
            InstrumentLighting.SetLamp(source, LampColor, LampIntensity * LampLevel, LampRange);
            var pool = World.Instance.BoatRoot.TransformPoint(LampAimPoint);
            InstrumentLighting.SetLampCone(pool - source, LampConeInnerDeg, LampConeOuterDeg);
            InstrumentLighting.SetLampBounce(pool, LampBounceRadius);
            InstrumentLighting.LampGlow = LampLevel * LampLensGlow;
        }
    }
}
