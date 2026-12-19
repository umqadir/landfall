using UnityEngine;

namespace Landfall.Play
{
    /// <summary>
    /// Global inputs of the instrument shader beyond what the sky drives (RenderSettings ambient and the main
    /// directional light): the red chart lamp, one analytic point light, and the deck colour seen low down in metal
    /// reflections. Static: there is one lamp and one deck.
    /// </summary>
    public static class InstrumentLighting
    {
        static readonly int s_LampPosition = Shader.PropertyToID("_LfLampPositionWS");
        static readonly int s_LampColor = Shader.PropertyToID("_LfLampColor");
        static readonly int s_LampGlow = Shader.PropertyToID("_LfLampGlow");
        static readonly int s_LampSpot = Shader.PropertyToID("_LfLampSpot");
        static readonly int s_LampCone = Shader.PropertyToID("_LfLampCone");
        static readonly int s_LampBounce = Shader.PropertyToID("_LfLampBounce");
        static readonly int s_LampBounceCentre = Shader.PropertyToID("_LfLampBounceCentre");

        /// <summary>Fraction of the lamp's 1 m irradiance that comes back off the table as an even fill around the pool
        /// (instrument shader ambient and reflections), so dark metal on the table stays findable at night.</summary>
        public const float LampBounce = 0.35f;

        static Vector3 s_BounceCentre;
        static float s_BounceRadius;
        static readonly int s_EnvGround = Shader.PropertyToID("_LfEnvGroundColor");

        /// <summary>Default deck colour for reflections: scrubbed teak (sRGB).</summary>
        public static readonly Color DefaultGroundColor = new Color(0.36f, 0.28f, 0.19f);

        /// <summary>True after <see cref="SetLamp"/> with a positive intensity, until <see cref="SetLampOff"/>.</summary>
        public static bool LampOn { get; private set; }

        /// <summary>Lamp position in world space (last set).</summary>
        public static Vector3 LampPosition { get; private set; }

        /// <summary>Lamp irradiance at 1 m, linear RGB (zero when off).</summary>
        public static Color LampIrradiance { get; private set; }

        /// <summary>Lamp range in metres (last set).</summary>
        public static float LampRange { get; private set; } = 1f;

        /// <summary>Beam axis of the lamp's cone in world space (unit), or zero for a bare point light.</summary>
        public static Vector3 LampAxis { get; private set; }

        static float s_ConeInnerCos = -2f, s_ConeOuterCos = -3f;

        /// <summary>
        /// Turns the chart lamp on at a world position, as a bare point light (see <see cref="SetLampCone"/>).
        /// <paramref name="color"/> is sRGB; <paramref name="intensity"/> is the
        /// irradiance it gives at 1 m (the shader falls off as 1/d^2 with a smooth window to zero at
        /// <paramref name="range"/> metres). Also sets <see cref="LampGlow"/> to 1 so LampRed lenses glow.
        /// </summary>
        public static void SetLamp(Vector3 worldPosition, Color color, float intensity, float range)
        {
            LampPosition = worldPosition;
            LampOn = intensity > 0f;
            var c = color.linear * Mathf.Max(0f, intensity);
            LampIrradiance = LampOn ? c : Color.black;
            LampRange = Mathf.Max(0.01f, range);
            Shader.SetGlobalVector(s_LampPosition, new Vector4(worldPosition.x, worldPosition.y, worldPosition.z, Mathf.Max(0.01f, range)));
            Shader.SetGlobalVector(s_LampColor, new Vector4(c.r, c.g, c.b, 0f));
            LampGlow = LampOn ? 1f : 0f;
            SetLampCone(Vector3.zero, 180f, 180f);
            SetLampBounce(worldPosition, 0f);
        }

        /// <summary>Spreads the lamp's bounce (<see cref="LampBounce"/>) over a sphere of <paramref name="radius"/> metres
        /// round the pool at <paramref name="centreWorld"/>, fading smoothly to nothing at its edge; zero radius, no bounce.
        /// <see cref="SetLamp"/> resets it, so call this after.</summary>
        public static void SetLampBounce(Vector3 centreWorld, float radius)
        {
            s_BounceCentre = centreWorld;
            s_BounceRadius = Mathf.Max(0f, radius);
            var b = LampIrradiance * (s_BounceRadius > 0f ? LampBounce : 0f);
            Shader.SetGlobalVector(s_LampBounce, new Vector4(b.r, b.g, b.b, Mathf.Max(0.01f, s_BounceRadius)));
            Shader.SetGlobalVector(s_LampBounceCentre, centreWorld);
        }

        /// <summary>Narrows the lamp to a soft-edged cone along <paramref name="axisWorld"/>: full strength within
        /// <paramref name="innerDeg"/> of the axis, fading (smoothstep, squared) to nothing at <paramref name="outerDeg"/>.
        /// A zero axis makes it a bare point light again. <see cref="SetLamp"/> resets it, so call this after.</summary>
        public static void SetLampCone(Vector3 axisWorld, float innerDeg, float outerDeg)
        {
            LampAxis = axisWorld.sqrMagnitude > 0f ? axisWorld.normalized : Vector3.zero;
            s_ConeInnerCos = Mathf.Cos(Mathf.Min(innerDeg, outerDeg - 0.1f) * Mathf.Deg2Rad);
            s_ConeOuterCos = Mathf.Cos(outerDeg * Mathf.Deg2Rad);
            Shader.SetGlobalVector(s_LampSpot, new Vector4(LampAxis.x, LampAxis.y, LampAxis.z, s_ConeOuterCos));
            Shader.SetGlobalVector(s_LampCone, new Vector4(s_ConeInnerCos, 0f, 0f, 0f));
        }

        /// <summary>Strength of the lamp's cone (0..1) toward a world position; 1 without a cone. Matches LfLamp.hlsl.</summary>
        public static float LampConeFactor(Vector3 position)
        {
            if (LampAxis == Vector3.zero) return 1f;
            float c = Vector3.Dot((position - LampPosition).normalized, LampAxis);
            float t = Mathf.Clamp01((c - s_ConeOuterCos) / (s_ConeInnerCos - s_ConeOuterCos));
            t = t * t * (3f - 2f * t);
            return t * t;
        }

        /// <summary>Moves the lamp without changing its colour (for a lamp that swings on its bracket).</summary>
        public static void MoveLamp(Vector3 worldPosition)
        {
            LampPosition = worldPosition;
            var v = Shader.GetGlobalVector(s_LampPosition);
            Shader.SetGlobalVector(s_LampPosition, new Vector4(worldPosition.x, worldPosition.y, worldPosition.z, v.w));
        }

        /// <summary>Turns the lamp's light and glow off.</summary>
        public static void SetLampOff()
        {
            LampOn = false;
            LampIrradiance = Color.black;
            Shader.SetGlobalVector(s_LampColor, Vector4.zero);
            Shader.SetGlobalVector(s_LampBounce, Vector4.zero);
            s_BounceRadius = 0f;
            LampGlow = 0f;
        }

        /// <summary>Multiplier (0..1) on the emission of LampRed lenses. SetLamp/SetLampOff set it to 1/0; set it in
        /// between to fade the lens with the light.</summary>
        public static float LampGlow
        {
            get => Shader.GetGlobalFloat(s_LampGlow);
            set => Shader.SetGlobalFloat(s_LampGlow, Mathf.Clamp01(value));
        }

        /// <summary>Deck colour (sRGB) that metals reflect when looking steeply down.</summary>
        public static void SetGroundColor(Color albedo)
        {
            var c = albedo.linear;
            Shader.SetGlobalVector(s_EnvGround, new Vector4(c.r, c.g, c.b, 1f));
        }

        /// <summary>
        /// Approximate irradiance (linear RGB) the instrument shader's diffuse term gives a surface at
        /// <paramref name="position"/> with normal <paramref name="normal"/>: ambient probe + main light + lamp. For things
        /// the shader does not light, such as TextMeshPro labels (<see cref="KitText"/>'s lit labels).
        /// </summary>
        public static Color Irradiance(Vector3 position, Vector3 normal)
        {
            s_Dir[0] = normal;
            RenderSettings.ambientProbe.Evaluate(s_Dir, s_Result);
            var e = s_Result[0];
            var sun = MainLight();
            if (sun != null)
                e += sun.color.linear * sun.intensity * Mathf.Max(0f, Vector3.Dot(normal, -sun.transform.forward));
            if (LampOn)
            {
                var lv = LampPosition - position;
                float d2 = Mathf.Max(lv.sqrMagnitude, 0.0025f);
                float r2 = LampRange * LampRange;
                float win = Mathf.Clamp01(1f - d2 * d2 / (r2 * r2));
                e += LampIrradiance * (win * win / d2 * LampConeFactor(position) * Mathf.Max(0f, Vector3.Dot(normal, lv.normalized)));
                if (s_BounceRadius > 0f)
                {
                    float b2 = (s_BounceCentre - position).sqrMagnitude, rb2 = s_BounceRadius * s_BounceRadius;
                    float bwin = Mathf.Clamp01(1f - b2 * b2 / (rb2 * rb2));
                    e += LampIrradiance * (LampBounce * bwin * bwin);
                }
            }
            return e;
        }

        static readonly Vector3[] s_Dir = new Vector3[1];
        static readonly Color[] s_Result = new Color[1];
        static Light s_MainLight;
        static int s_MainLightFrame = -1;

        /// <summary>The light URP treats as main: RenderSettings.sun, else the brightest enabled directional light.
        /// Refreshed at most once per 30 frames.</summary>
        public static Light MainLight()
        {
            if (RenderSettings.sun != null && RenderSettings.sun.isActiveAndEnabled) return RenderSettings.sun;
            if (s_MainLight != null && s_MainLight.isActiveAndEnabled && Time.frameCount - s_MainLightFrame < 30) return s_MainLight;
            s_MainLightFrame = Time.frameCount;
            s_MainLight = null;
            foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (l.type == LightType.Directional && l.isActiveAndEnabled && (s_MainLight == null || l.intensity > s_MainLight.intensity))
                    s_MainLight = l;
            return s_MainLight;
        }

        /// <summary>Lamp off, default deck colour. Called by InstrumentsRoot.Install.</summary>
        public static void ResetToDefaults()
        {
            SetLampOff();
            SetGroundColor(DefaultGroundColor);
        }
    }
}
