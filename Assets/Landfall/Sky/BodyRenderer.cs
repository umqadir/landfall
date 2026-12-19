using UnityEngine;

namespace Landfall.Sky
{
    /// <summary>
    /// Sun and Moon discs: one quad each (Shaders/Sky/Resources/LandfallSky/Bodies.shader), built around the apparent
    /// centre in the vertex shader. The shader reads the bodies from the sky globals; this class only switches each
    /// renderer off when its body is absent or wholly below the sea horizon, and sets the Moon's phase-dependent
    /// luminance scale. Planets are point sources drawn by StarRenderer.
    /// </summary>
    sealed class BodyRenderer : ISkyPart
    {
        public const string ShaderName = "Bodies";
        public const string MoonKeyword = "LANDFALL_MOON";

        static readonly int MoonLuminanceId = Shader.PropertyToID("_MoonLuminance");

        // Full-Moon disc luminance: V = -12.73 at phase angle 0 and mean distance (Allen's Astrophysical Quantities,
        // 4th ed., ed. Cox 2000: V = -12.73 + 0.026|a| + 4e-9 a^4, a in degrees), illuminance 2.54e-6 lx per V = 0 outside
        // the atmosphere (Allen), over the mean disc, semi-diameter asin(1737.4 km / 384400 km) = 15.54':
        // 0.3139 lx / 6.42e-5 sr = 4890 cd/m2. Surface brightness does not depend on the distance.
        const double FullMoonVmag = -12.73;
        const double LuxAtVmagZero = 2.54e-6;
        const double MoonRadiusKm = 1737.4, MoonMeanDistanceKm = 384400.0;

        /// <summary>Clamp of the phase angle for the phase law, degrees; the published fit stops being meaningful
        /// near new Moon, where the disc is invisible anyway.</summary>
        const double MaxPhaseAngleDeg = 170.0;

        /// <summary>Margin below the horizon before a body is switched off, degrees (covers the anti-aliasing ramp).</summary>
        const float HorizonMarginDeg = 0.25f;

        static readonly double FullMoonLuminance = ComputeFullMoonLuminance();

        Material m_SunMaterial, m_MoonMaterial;
        MeshRenderer m_Sun, m_Moon;

        public void Install(SkyRoot root)
        {
            var shader = SkyLayout.LoadShader(ShaderName);
            if (shader == null) return;
            var mesh = BuildQuad();
            m_SunMaterial = new Material(shader) { name = "Sun", renderQueue = SkyLayout.BodiesQueue };
            m_MoonMaterial = new Material(shader) { name = "Moon", renderQueue = SkyLayout.BodiesQueue };
            m_MoonMaterial.EnableKeyword(MoonKeyword);
            m_Sun = root.CreateRenderer("Sun", mesh, m_SunMaterial);
            m_Moon = root.CreateRenderer("Moon", mesh, m_MoonMaterial);
            m_Sun.enabled = m_Moon.enabled = false;
        }

        public void Apply(in SkyInputs inputs)
        {
            if (m_Sun == null) return;
            m_Sun.enabled = AboveHorizon(inputs.Sun, inputs);
            bool moon = AboveHorizon(inputs.Moon, inputs);
            m_Moon.enabled = moon;
            if (moon) m_MoonMaterial.SetFloat(MoonLuminanceId, (float)MoonLuminanceScale(inputs.Moon.IlluminatedFraction));
        }

        /// <summary>True when any part of the body's apparent disc can be above the sea horizon.</summary>
        static bool AboveHorizon(in BodyInput body, in SkyInputs inputs)
        {
            if (!body.Present || !(body.SdRad > 0f)) return false;
            float upperLimbTrue = body.AltTrueDeg + body.SdRad * Mathf.Rad2Deg;
            float upperLimbApparent = SkyRefraction.ApparentAltDeg(upperLimbTrue, inputs.RefractionF);
            return upperLimbApparent > -inputs.DipRad * Mathf.Rad2Deg - HorizonMarginDeg;
        }

        /// <summary>
        /// The shader's Lommel-Seeliger shading is 2 x scale x mu0/(mu0 + mu). Its disc integral relative to full Moon is
        /// Phi(a) = 1 - sin(a/2) tan(a/2) ln cot(a/4) (phase angle a), so the scale that makes the disc as a whole follow the
        /// published phase curve 10^(-0.4 (0.026 a + 4e-9 a^4)) is that curve over Phi(a), times the full-Moon luminance.
        /// Phase angle from the illuminated fraction k = (1 + cos a) / 2.
        /// </summary>
        internal static double MoonLuminanceScale(double illuminatedFraction)
        {
            double cosA = System.Math.Max(-1.0, System.Math.Min(1.0, 2.0 * illuminatedFraction - 1.0));
            double aDeg = System.Math.Min(System.Math.Acos(cosA) * (180.0 / System.Math.PI), MaxPhaseAngleDeg);
            double a = aDeg * (System.Math.PI / 180.0);
            double phi = a < 1e-6 ? 1.0 : 1.0 - System.Math.Sin(a / 2) * System.Math.Tan(a / 2) * System.Math.Log(1.0 / System.Math.Tan(a / 4));
            double curve = System.Math.Pow(10.0, -0.4 * (0.026 * aDeg + 4e-9 * aDeg * aDeg * aDeg * aDeg));
            return FullMoonLuminance * curve / phi;
        }

        static double ComputeFullMoonLuminance()
        {
            double lux = LuxAtVmagZero * System.Math.Pow(10.0, -0.4 * FullMoonVmag);
            double sd = System.Math.Asin(MoonRadiusKm / MoonMeanDistanceKm);
            return lux / (System.Math.PI * sd * sd);
        }

        static Mesh BuildQuad()
        {
            var mesh = new Mesh { name = "Body quad" };
            mesh.vertices = new[] { new Vector3(-1f, -1f, 0f), new Vector3(1f, -1f, 0f), new Vector3(1f, 1f, 0f), new Vector3(-1f, 1f, 0f) };
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            mesh.bounds = SkyLayout.Everywhere;
            mesh.UploadMeshData(true);
            return mesh;
        }
    }
}
