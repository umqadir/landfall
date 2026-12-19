using System;
using Landfall.Core;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace Landfall.Sky
{
    /// <summary>
    /// The sky background: one full-screen pass (Shaders/Sky/Resources/LandfallSky/Background.shader) that draws the
    /// atmosphere above the sea horizon, the analytic sea below it and the eye's glare around the Sun and Moon; the
    /// atmosphere's look-up tables (AtmosphereLut.shader), rebaked only when a light's altitude moves; and the lighting
    /// published for solid objects (SkyLighting). Also clears the head camera to black.
    /// </summary>
    sealed class BackgroundRenderer : ISkyPart
    {
        const int SkyViewW = 192, SkyViewH = 128;   // SKY_VIEW_LUT_W/H in SkyAtmosphere.hlsl
        const int PassTransmittance = 0, PassMultiScattering = 1, PassSkyView = 2, PassSummary = 3;

        /// <summary>Rebake a sky-view table when its light's altitude has moved this far (deg).</summary>
        const float RebakeAltDeg = 0.005f;

        static readonly int TargetSize = Shader.PropertyToID("_TargetSize");
        static readonly int AtmLight = Shader.PropertyToID("_AtmLight");
        static readonly int AtmSummary = Shader.PropertyToID("_AtmSummary");
        static readonly int TransmittanceLut = Shader.PropertyToID("_TransmittanceLut");
        static readonly int MultiScatLut = Shader.PropertyToID("_MultiScatLut");
        static readonly int SunViewLut = Shader.PropertyToID("_SunViewLut");
        static readonly int MoonViewLut = Shader.PropertyToID("_MoonViewLut");
        static readonly int BgSunLut = Shader.PropertyToID("_BgSunLut");
        static readonly int BgMoonLut = Shader.PropertyToID("_BgMoonLut");
        static readonly int BgLutScale = Shader.PropertyToID("_BgLutScale");
        static readonly int BgSunE = Shader.PropertyToID("_BgSunE");
        static readonly int BgMoonE = Shader.PropertyToID("_BgMoonE");
        static readonly int BgNight = Shader.PropertyToID("_BgNight");
        static readonly int BgWater = Shader.PropertyToID("_BgWater");
        static readonly int BgAir = Shader.PropertyToID("_BgAir");
        static readonly int BgSea = Shader.PropertyToID("_BgSea");
        static readonly int BgGlare = Shader.PropertyToID("_BgGlare");
        static readonly int BgWaveK = Shader.PropertyToID("_BgWaveK");
        static readonly int BgWaveA = Shader.PropertyToID("_BgWaveA");

        Material m_Background, m_Lut;
        RenderTexture m_Transmittance, m_MultiScat, m_SunView, m_MoonView, m_Summary;
        CommandBuffer m_Cmd;
        MaterialPropertyBlock m_SunBlock, m_MoonBlock, m_SummaryBlock, m_StaticBlock;
        SkyLighting m_Lighting;
        Action<AsyncGPUReadbackRequest> m_OnSummary;
        bool m_ReadbackPending;

        // State of the baked sky-view tables: what they were baked for, and 1/exposure they hold (to cd/m2).
        float m_SunAlt = float.NaN, m_SunExposure, m_MoonAlt = float.NaN, m_MoonK, m_MoonExposure;
        bool m_SunValid, m_MoonValid;
        float m_UnresolvedSigma2;

        /// <summary>Sky light from the last summary read back (lux): Sun on horizontal, Sun on vertical, Moon on
        /// horizontal, Moon on vertical. Physical, per unit of nothing; zero until the first read-back arrives.</summary>
        internal readonly Vector3[] SkyIrradiance = new Vector3[4];

        public void Install(SkyRoot root)
        {
            SkyGlobals.ZenithOpticalDepth = Atmosphere.ZenithOpticalDepth;

            if (root.Rig != null && root.Rig.HeadCamera != null)
            {
                root.Rig.HeadCamera.clearFlags = CameraClearFlags.SolidColor;
                root.Rig.HeadCamera.backgroundColor = Color.black;
            }

            var bgShader = SkyLayout.LoadShader("Background");
            var lutShader = SkyLayout.LoadShader("AtmosphereLut");
            if (bgShader == null || lutShader == null) return;
            m_Background = new Material(bgShader) { name = "Sky Background", renderQueue = SkyLayout.BackgroundQueue };
            m_Lut = new Material(lutShader) { name = "Sky Atmosphere LUT" };

            bool floatLinear = SystemInfo.IsFormatSupported(GraphicsFormat.R32G32B32A32_SFloat, GraphicsFormatUsage.Linear);
            var precise = floatLinear ? GraphicsFormat.R32G32B32A32_SFloat : GraphicsFormat.R16G16B16A16_SFloat;
            m_Transmittance = Rt("Sky Transmittance LUT", 256, 64, precise);
            m_MultiScat = Rt("Sky Multiple Scattering LUT", 32, 32, precise);
            m_SunView = Rt("Sky View LUT (Sun)", SkyViewW, SkyViewH, GraphicsFormat.R16G16B16A16_SFloat);
            m_MoonView = Rt("Sky View LUT (Moon)", SkyViewW, SkyViewH, GraphicsFormat.R16G16B16A16_SFloat);
            m_Summary = Rt("Sky Irradiance Summary", 4, 1, GraphicsFormat.R32G32B32A32_SFloat);
            m_Summary.filterMode = FilterMode.Point;

            m_Cmd = new CommandBuffer { name = "Sky atmosphere LUTs" };
            m_SunBlock = new MaterialPropertyBlock();
            m_MoonBlock = new MaterialPropertyBlock();
            m_SummaryBlock = new MaterialPropertyBlock();
            m_StaticBlock = new MaterialPropertyBlock();
            m_OnSummary = OnSummary;
            Atmosphere.SetCoefficients();

            // Transmittance, then multiple scattering, both fixed for the session.
            m_StaticBlock.SetVector(TargetSize, new Vector4(256, 64, 0, 0));
            m_StaticBlock.SetVector(AtmLight, new Vector4(0f, 1f, 1f, Atmosphere.SunAngularRadiusRad));
            m_Cmd.Clear();
            m_Cmd.SetRenderTarget(m_Transmittance);
            m_Cmd.DrawProcedural(Matrix4x4.identity, m_Lut, PassTransmittance, MeshTopology.Triangles, 3, 1, m_StaticBlock);
            Graphics.ExecuteCommandBuffer(m_Cmd);
            m_StaticBlock.SetVector(TargetSize, new Vector4(32, 32, 0, 0));
            m_StaticBlock.SetTexture(TransmittanceLut, m_Transmittance);
            m_Cmd.Clear();
            m_Cmd.SetRenderTarget(m_MultiScat);
            m_Cmd.DrawProcedural(Matrix4x4.identity, m_Lut, PassMultiScattering, MeshTopology.Triangles, 3, 1, m_StaticBlock);
            Graphics.ExecuteCommandBuffer(m_Cmd);

            m_Background.SetTexture(BgSunLut, m_SunView);
            m_Background.SetTexture(BgMoonLut, m_MoonView);
            Shader.SetGlobalVector(BgGlare, new Vector4(1f + Mathf.Pow(Glare.AgeYears / 62.5f, 4f), Glare.Pigmentation, Glare.ScopeVeilPerSr, 0f));
            Vector3 air = Atmosphere.SeaLevelExtinctionPerM;
            Shader.SetGlobalVector(BgAir, new Vector4(air.x, air.y, air.z, Sea.SphereRadiusM));
            Vector3 tau = Atmosphere.ZenithOpticalDepth;
            Shader.SetGlobalVector(BgNight, new Vector4((float)Visibility.NightSkyLuminanceCdM2, -1.442695f * tau.x, -1.442695f * tau.y, -1.442695f * tau.z));
            SeaState.Build(out var waveK, out var waveA, out float unresolvedSigma2);
            Shader.SetGlobalVectorArray(BgWaveK, waveK);
            Shader.SetGlobalVectorArray(BgWaveA, waveA);
            m_UnresolvedSigma2 = unresolvedSigma2;

            var mesh = new Mesh { name = "Sky full-screen triangle" };
            mesh.SetVertices(new[] { new Vector3(-1f, -1f, 0f), new Vector3(3f, -1f, 0f), new Vector3(-1f, 3f, 0f) });
            mesh.SetTriangles(new[] { 0, 1, 2 }, 0, false);
            mesh.bounds = SkyLayout.Everywhere;
            root.CreateRenderer("Sky Background", mesh, m_Background);

            m_Lighting = new SkyLighting(root.transform);
        }

        static RenderTexture Rt(string name, int w, int h, GraphicsFormat format)
        {
            var rt = new RenderTexture(w, h, format, GraphicsFormat.None)
            {
                name = name, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, useMipMap = false, autoGenerateMips = false,
            };
            rt.Create();
            return rt;
        }

        public void Apply(in SkyInputs s)
        {
            if (m_Background == null) return;
            float exposure = s.Exposure;
            float f = s.RefractionF;

            // ---- sky-view tables
            bool baked = false;
            if (s.Sun.Present)
            {
                float alt = s.Sun.AltTrueDeg;
                if (!m_SunValid || Mathf.Abs(alt - m_SunAlt) > RebakeAltDeg || OutOfRange(exposure, m_SunExposure))
                {
                    BakeSkyView(m_SunView, m_SunBlock, alt, (float)Visibility.SunIlluminanceLux * exposure, s.Sun.SdRad);
                    m_SunAlt = alt;
                    m_SunExposure = exposure;
                    m_SunValid = baked = true;
                }
            }
            else if (m_SunValid) { m_SunValid = false; baked = true; }

            bool moonUp = s.Moon.Present && s.Moon.IlluminatedFraction > 0f;
            if (moonUp)
            {
                float alt = s.Moon.AltTrueDeg, k = s.Moon.IlluminatedFraction;
                if (!m_MoonValid || Mathf.Abs(alt - m_MoonAlt) > RebakeAltDeg || Mathf.Abs(k - m_MoonK) > 1e-3f || OutOfRange(exposure, m_MoonExposure))
                {
                    BakeSkyView(m_MoonView, m_MoonBlock, alt, (float)Atmosphere.MoonIlluminanceLux(alt, k) * exposure, s.Moon.SdRad);
                    m_MoonAlt = alt;
                    m_MoonK = k;
                    m_MoonExposure = exposure;
                    m_MoonValid = baked = true;
                }
            }
            else if (m_MoonValid) { m_MoonValid = false; baked = true; }

            if (baked) BakeSummary();

            // ---- per-frame uniforms
            Vector3 sunE = s.Sun.Present ? LightAtEye(s.Sun, (float)Visibility.SunIlluminanceLux, s.DipRad, f, out _) : Vector3.zero;
            Vector3 moonE = moonUp ? LightAtEye(s.Moon, (float)Atmosphere.MoonIlluminanceLux(s.Moon.AltTrueDeg, s.Moon.IlluminatedFraction), s.DipRad, f, out _) : Vector3.zero;
            float sunSin = s.Sun.Present ? Mathf.Max(SkyRefraction.ApparentDir(s.Sun.DirTrue, f).y, 0f) : 0f;
            float moonSin = moonUp ? Mathf.Max(SkyRefraction.ApparentDir(s.Moon.DirTrue, f).y, 0f) : 0f;

            float night = (float)Visibility.NightSkyLuminanceCdM2;
            Vector3 skyUp = (m_SunValid ? SkyIrradiance[0] : Vector3.zero) + (m_MoonValid ? SkyIrradiance[2] : Vector3.zero)
                            + Vector3.one * (Mathf.PI * night);
            Vector3 skyVertical = (m_SunValid ? SkyIrradiance[1] : Vector3.zero) + (m_MoonValid ? SkyIrradiance[3] : Vector3.zero)
                                  + Vector3.one * (0.5f * Mathf.PI * night);
            Vector3 downwelling = skyUp + sunE * sunSin + moonE * moonSin;   // E_d at the sea surface, lux
            Vector3 water = Vector3.Scale(Sea.RemoteSensingReflectance, downwelling);

            Shader.SetGlobalVector(BgLutScale, new Vector4(m_SunValid ? 1f / m_SunExposure : 0f, m_MoonValid ? 1f / m_MoonExposure : 0f, 0f, 0f));
            Shader.SetGlobalVector(BgSunE, sunE);
            Shader.SetGlobalVector(BgMoonE, moonE);
            Shader.SetGlobalVector(BgWater, new Vector4(water.x, water.y, water.z, m_UnresolvedSigma2));
            float h = Mathf.Max(s.HeightOfEyeM, 0.01f);
            double R = Sea.SphereRadiusM;
            double sinDip = Math.Sqrt(h * (2.0 * R + h)) / (R + h);
            Shader.SetGlobalVector(BgSea, new Vector4((float)sinDip, (float)(h * (2.0 * R + h) / (R + h)), (float)Math.Sqrt(h * (2.0 * R + h)), 0f));

            m_Lighting.Apply(in s, sunE, moonE, skyUp, skyVertical, downwelling);
        }

        static bool OutOfRange(float exposure, float baked) => !(exposure < baked * 64f && exposure > baked / 64f);

        void BakeSkyView(RenderTexture target, MaterialPropertyBlock block, float altDeg, float scale, float angularRadius)
        {
            float a = altDeg * Mathf.Deg2Rad;
            block.SetVector(TargetSize, new Vector4(SkyViewW, SkyViewH, 0f, 0f));
            block.SetVector(AtmLight, new Vector4(Mathf.Sin(a), Mathf.Cos(a), scale, angularRadius > 0f ? angularRadius : Atmosphere.SunAngularRadiusRad));
            block.SetTexture(TransmittanceLut, m_Transmittance);
            block.SetTexture(MultiScatLut, m_MultiScat);
            m_Cmd.Clear();
            m_Cmd.SetRenderTarget(target);
            m_Cmd.DrawProcedural(Matrix4x4.identity, m_Lut, PassSkyView, MeshTopology.Triangles, 3, 1, block);
            Graphics.ExecuteCommandBuffer(m_Cmd);
        }

        void BakeSummary()
        {
            m_SummaryBlock.SetVector(TargetSize, new Vector4(4f, 1f, 0f, 0f));
            m_SummaryBlock.SetVector(AtmSummary, new Vector4(m_SunValid ? 1f / m_SunExposure : 0f, m_MoonValid ? 1f / m_MoonExposure : 0f,
                m_SunValid ? 1f : 0f, m_MoonValid ? 1f : 0f));
            m_SummaryBlock.SetTexture(SunViewLut, m_SunView);
            m_SummaryBlock.SetTexture(MoonViewLut, m_MoonView);
            m_Cmd.Clear();
            m_Cmd.SetRenderTarget(m_Summary);
            m_Cmd.DrawProcedural(Matrix4x4.identity, m_Lut, PassSummary, MeshTopology.Triangles, 3, 1, m_SummaryBlock);
            Graphics.ExecuteCommandBuffer(m_Cmd);
            if (!m_ReadbackPending && SystemInfo.supportsAsyncGPUReadback)
            {
                m_ReadbackPending = true;
                AsyncGPUReadback.Request(m_Summary, 0, m_OnSummary);
            }
        }

        void OnSummary(AsyncGPUReadbackRequest req)
        {
            m_ReadbackPending = false;
            if (req.hasError) return;
            NativeArray<Vector4> data = req.GetData<Vector4>();
            for (int i = 0; i < 4 && i < data.Length; i++) SkyIrradiance[i] = data[i];
        }

        /// <summary>Illuminance at the eye on a surface facing a light (lux, linear sRGB): above-atmosphere value x
        /// the same extinction as SkyExtinction (SkyCommon.hlsl) x the part of the disc above the sea horizon.</summary>
        internal static Vector3 LightAtEye(in BodyInput body, float lux, float dipRad, float f, out float apparentAltDeg)
        {
            apparentAltDeg = SkyRefraction.AltDeg(SkyRefraction.ApparentDir(body.DirTrue, f));
            float sdDeg = Mathf.Max(body.SdRad, 1e-4f) * Mathf.Rad2Deg;
            float above = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(((apparentAltDeg + dipRad * Mathf.Rad2Deg) / sdDeg + 1f) * 0.5f));
            Vector3 t = Atmosphere.Extinction(apparentAltDeg);
            return t * (lux * above);
        }
    }

    /// <summary>
    /// Coefficients of the atmosphere model, per km at sea level, for three channels at 611, 549 and 464 nm: the
    /// dominant wavelengths of the sRGB primaries against D65 (IEC 61966-2-1 chromaticities on the CIE 1931 2-degree
    /// locus), so that ozone's Chappuis band, which peaks near 600 nm, takes the red out of the twilight sky as it does
    /// for the eye. (Hillaire 2020 uses 680/550/440 nm, where ozone barely touches red and deep twilight turns purple.)
    /// </summary>
    static class Atmosphere
    {
        // Spherical Earth and top of the atmosphere (Bruneton 2017; Hillaire 2020).
        public const float GroundRadiusKm = 6360f, TopRadiusKm = 6460f;

        public static readonly Vector3 WavelengthsUm = new Vector3(0.611f, 0.549f, 0.464f);

        // Rayleigh scattering at sea level: 1.24062e-6 lambda(um)^-4 per m, scale height 8 km (Bruneton 2017 demo,
        // kRayleigh; 13.56e-6 /m at 550 nm as in Hillaire 2020).
        public static readonly Vector3 Rayleigh = new Vector3(Rayl(0.611f), Rayl(0.549f), Rayl(0.464f));
        public const float RayleighScaleHeightKm = 8f;
        static float Rayl(float um) => 1.24062e-3f / (um * um * um * um);

        // Aerosol: maritime. Smirnov et al. (2009), "Maritime Aerosol Network as a component of AERONET", JGR 114, D06204:
        // globally averaged oceanic optical depth 0.11 at 500 nm, Angstrom parameter 0.6 (440-870 nm). Vertical profile
        // exponential with the 1.2 km scale height, single-scattering albedo 3.996/4.40 and Cornette-Shanks g = 0.8 of
        // Hillaire 2020.
        public const float AerosolDepth500 = 0.11f, AerosolAngstrom = 0.6f, AerosolScaleHeightKm = 1.2f;
        public const float AerosolSingleScatteringAlbedo = 3.996f / 4.40f, AerosolG = 0.8f;

        // Ozone absorption at the layer peak, 1/km: 300 Dobson units over a tent profile 10..40 km peaking at 25 km
        // (column = 15 km x peak, peak number density 300 x 2.687e20 / 15000 m^-3), times the absorption cross-sections
        // of Serdyuchenko/Gorshelev et al. (2014) at 233 K, 10 nm bin averages as tabulated in the Bruneton 2017 demo
        // (bins 610, 540, 460 nm: 4.305e-25, 3.091e-25, 3.669e-26 m^2).
        public static readonly Vector3 Ozone = new Vector3(4.305e-25f, 3.091e-25f, 3.669e-26f) * (300f * 2.687e20f / 15000f * 1e3f);
        const float OzoneColumnKm = 15f;

        // Sea albedo for the multiple-scattering bounce: about 0.06 (Payne 1972, J. Atmos. Sci. 29, 959).
        public const float SeaAlbedo = 0.06f;

        // Mean angular radius of the Sun (rad), used when a body carries no semi-diameter.
        public const float SunAngularRadiusRad = 4.65e-3f;

        public static Vector3 AerosolExtinction => new Vector3(Aerosol(611f), Aerosol(549f), Aerosol(464f));

        static float Aerosol(float nm) => AerosolDepth500 * Mathf.Pow(nm / 500f, -AerosolAngstrom) / AerosolScaleHeightKm;

        /// <summary>Vertical optical depth (r, g, b, V = the 550 nm channel), for SkyGlobals.ZenithOpticalDepth.</summary>
        public static Vector4 ZenithOpticalDepth
        {
            get
            {
                Vector3 t = Rayleigh * RayleighScaleHeightKm + AerosolExtinction * AerosolScaleHeightKm + Ozone * OzoneColumnKm;
                return new Vector4(t.x, t.y, t.z, t.y);
            }
        }

        /// <summary>Extinction coefficient of the air at sea level, 1/m (ozone is absent there).</summary>
        public static Vector3 SeaLevelExtinctionPerM => (Rayleigh + AerosolExtinction) * 1e-3f;

        /// <summary>Publishes the coefficients as shader globals for AtmosphereLut.shader (material values set once can be
        /// dropped when the editor reloads a shader; globals are not).</summary>
        public static void SetCoefficients()
        {
            Vector3 mie = AerosolExtinction;
            Shader.SetGlobalVector("_AtmRayleigh", new Vector4(Rayleigh.x, Rayleigh.y, Rayleigh.z, RayleighScaleHeightKm));
            Shader.SetGlobalVector("_AtmMieExt", new Vector4(mie.x, mie.y, mie.z, AerosolScaleHeightKm));
            Vector3 sc = mie * AerosolSingleScatteringAlbedo;
            Shader.SetGlobalVector("_AtmMieScat", new Vector4(sc.x, sc.y, sc.z, AerosolG));
            Shader.SetGlobalVector("_AtmOzone", new Vector4(Ozone.x, Ozone.y, Ozone.z, 0f));
            // Viewer on the sea surface: the height of eye (a few metres) is below anything the tables resolve.
            Shader.SetGlobalVector("_AtmRadii", new Vector4(GroundRadiusKm, TopRadiusKm, GroundRadiusKm + 0.004f, SeaAlbedo));
        }

        /// <summary>Kasten and Young (1989) air mass, the float port of SkyAirMass in SkyCommon.hlsl.</summary>
        public static float AirMass(float apparentAltDeg)
        {
            float h = Mathf.Max(apparentAltDeg, -1f);
            return 1f / (Mathf.Sin(h * Mathf.Deg2Rad) + 0.50572f * Mathf.Pow(h + 6.07995f, -1.6364f));
        }

        /// <summary>SkyExtinction of SkyCommon.hlsl with this model's zenith optical depth.</summary>
        public static Vector3 Extinction(float apparentAltDeg)
        {
            Vector4 tau = ZenithOpticalDepth;
            float m = AirMass(apparentAltDeg);
            return new Vector3(Mathf.Exp(-tau.x * m), Mathf.Exp(-tau.y * m), Mathf.Exp(-tau.z * m));
        }

        /// <summary>
        /// The Moon's illuminance above the atmosphere on a surface facing it, lux: the factor P of USNO Circular 171
        /// (lines 1100-1110) as Core's Visibility implements it, recovered from Visibility's public illuminances
        /// (Moon illuminance with and without the Moon, divided by the Sun's direct + sky factor per lux at the same
        /// altitude). Altitude is clamped to 0..90 deg, where the factors are well conditioned.
        /// </summary>
        public static double MoonIlluminanceLux(double moonAltDeg, double illuminatedFraction)
        {
            double z = Math.Max(0.0, Math.Min(90.0, moonAltDeg));
            double withMoon = Visibility.HorizontalIlluminanceLux(-90.0, z, illuminatedFraction) - Visibility.HorizontalIlluminanceLux(-90.0, z, 0.0);
            double perLux = (Visibility.HorizontalIlluminanceLux(z, -90.0, 0.0) - Visibility.HorizontalIlluminanceLux(-90.0, -90.0, 0.0)) / Visibility.SunIlluminanceLux;
            return perLux > 0.0 ? withMoon / perLux : 0.0;
        }
    }

    /// <summary>Constants of the sea surface.</summary>
    static class Sea
    {
        /// <summary>Radius of the sphere whose geometric horizon is Core's dip: 0.0293 deg sqrt(h) = 5.1138e-4 sqrt(h)
        /// rad, and a sphere seen from height h has dip ~ sqrt(2 h / R), so R = 2 / (5.1138e-4)^2 m.</summary>
        public static readonly float SphereRadiusM = (float)(2.0 / Math.Pow(0.0293 * Math.PI / 180.0, 2.0));

        /// <summary>Remote-sensing reflectance of clear open-ocean water, sr^-1, for the 611/549/464 nm channels: NASA
        /// Ocean Biology Processing Group, SeaWiFS global statistics, "Oligotrophic Water" mean Rrs (443 nm 0.01055,
        /// 555 nm 0.00155, 670 nm 0.00021; oceancolor.gsfc.nasa.gov/data/analysis/global/st100_st100/tables/
        /// st100_st100_olig_comp.txt). Red is log-linear between 555 and 670 nm at 611 nm; green and blue take the
        /// nearest bands, 555 and 443 nm.</summary>
        public static readonly Vector3 RemoteSensingReflectance = new Vector3(0.000585f, 0.00155f, 0.01055f);
    }

    /// <summary>The eye glare parameters of the CIE 146:2002 general disability glare equation.</summary>
    static class Glare
    {
        public const float AgeYears = 35f;     // the "average observer" of Bara and Bao-Varela 2023
        public const float Pigmentation = 0.5f; // p: 0 dark, 0.5 brown, 1 blue-green eyes
        /// <summary>Veil over a scope's whole field from a light inside it, per steradian of the light's illuminance:
        /// a rendering choice (not a published value) large enough that an unshaded Sun whites out the field and a
        /// dense shade (path gain 1e-5) leaves it black.</summary>
        public const float ScopeVeilPerSr = 1f;
    }

    /// <summary>
    /// A calm open sea: Pierson and Moskowitz (1964) fully developed spectrum S(w) = alpha g^2 w^-5 exp(-beta (w0/w)^4),
    /// alpha = 8.1e-3, beta = 0.74, w0 = g / U, for a light breeze U = 3 m/s (significant height about 0.2 m, peak
    /// wavelength about 7 m), sampled in 6 frequency bands from 0.8 x the peak to 10 rad/s, each band's energy split
    /// between two deep-water components (w^2 = g k) travelling at different angles to the wind. The total slope
    /// variance is Cox and Munk's (1954) clean-surface value 0.003 + 5.12e-3 U; what the components do not carry stays
    /// statistical. The wind direction, the angles (a low-discrepancy sequence within 70 deg of the wind) and the
    /// phases are fixed choices.
    /// </summary>
    static class SeaState
    {
        public const int Count = 12;            // SKY_SEA_WAVES in SkySea.hlsl
        public const float WindMs = 3f;
        const float WindTowardDeg = 225f;       // azimuth the wind blows toward (a choice)
        const double MaxSpreadDeg = 70.0;

        public static void Build(out Vector4[] waveK, out Vector4[] waveA, out float unresolvedSigma2)
        {
            const int bands = Count / 2;
            const double g = 9.80665, alpha = 8.1e-3, beta = 0.74;
            double w0 = g / WindMs, wp = 0.877 * w0;
            double lo = 0.8 * wp, hi = 10.0;
            waveK = new Vector4[Count];
            waveA = new Vector4[Count];
            double resolved = 0.0;
            for (int i = 0; i < Count; i++)
            {
                int b = i / 2;
                double e0 = lo * Math.Pow(hi / lo, (double)b / bands), e1 = lo * Math.Pow(hi / lo, (double)(b + 1) / bands);
                double w = Math.Sqrt(e0 * e1) * (i % 2 == 0 ? 0.97 : 1.03);   // the pair straddles the band centre
                // Whole cycles per 3600 s, so the shader clock (wrapped at an hour) never jumps.
                w = Math.Round(w * 3600.0 / (2.0 * Math.PI)) * 2.0 * Math.PI / 3600.0;
                double S = alpha * g * g / Math.Pow(w, 5) * Math.Exp(-beta * Math.Pow(w0 / w, 4));
                double a = Math.Sqrt(S * (e1 - e0));   // half the band's variance: a^2/2 = S dw / 2
                double k = w * w / g;
                double spread = MaxSpreadDeg * (2.0 * ((0.5 + i * 0.7548776662) % 1.0) - 1.0);
                double dir = (WindTowardDeg + spread) * Math.PI / 180.0;
                double phase = 2.0 * Math.PI * ((i * 0.5698402910) % 1.0);
                double slope = a * k;
                waveK[i] = new Vector4((float)(k * Math.Sin(dir)), (float)(k * Math.Cos(dir)), (float)w, (float)phase);
                waveA[i] = new Vector4((float)slope, (float)k, (float)(slope * slope / 4.0), 0f);
                resolved += slope * slope / 4.0;
            }
            double coxMunkPerAxis = 0.5 * (0.003 + 5.12e-3 * WindMs);
            unresolvedSigma2 = (float)Math.Max(coxMunkPerAxis - resolved, 0.002);
        }
    }
}
