using UnityEngine;

namespace Landfall.Sky
{
    /// <summary>The shader globals declared in Shaders/Sky/SkyCommon.hlsl.</summary>
    static class SkyGlobals
    {
        static readonly int EquatorToWorld = Shader.PropertyToID("_SkyEquatorToWorld");
        static readonly int Refraction = Shader.PropertyToID("_SkyRefraction");
        static readonly int Horizon = Shader.PropertyToID("_SkyHorizon");
        static readonly int Exposure = Shader.PropertyToID("_SkyExposure");
        static readonly int SunDirTrue = Shader.PropertyToID("_SkySunDirTrue");
        static readonly int SunDirApp = Shader.PropertyToID("_SkySunDirApp");
        static readonly int MoonDirTrue = Shader.PropertyToID("_SkyMoonDirTrue");
        static readonly int MoonDirApp = Shader.PropertyToID("_SkyMoonDirApp");
        static readonly int MoonLight = Shader.PropertyToID("_SkyMoonLight");
        static readonly int ZenithTau = Shader.PropertyToID("_SkyZenithTau");
        static readonly int Cam = Shader.PropertyToID("_SkyCam");

        /// <summary>Vertical optical depth of the atmosphere (r, g, b, V). Owned by the atmosphere model, which
        /// sets it to match its own coefficients.</summary>
        public static Vector4 ZenithOpticalDepth = new Vector4(0.13f, 0.21f, 0.40f, 0.21f);

        public static void Push(in SkyInputs s)
        {
            float f = s.RefractionF;
            Shader.SetGlobalMatrix(EquatorToWorld, s.EquatorToWorld);
            Shader.SetGlobalVector(Refraction, new Vector4(f, SkyRefraction.JoinR0, SkyRefraction.JoinSlope, 0f));
            Shader.SetGlobalVector(Horizon, new Vector4(-Mathf.Sin(s.DipRad), s.DipRad, s.SeaLevelY, s.HeightOfEyeM));
            Shader.SetGlobalVector(Exposure, new Vector4(s.Exposure, s.LimitingMagnitude, s.HorizonContrast, Mathf.Repeat(s.TimeSec, 3600f)));
            Shader.SetGlobalVector(SunDirTrue, Dir(s.Sun.DirTrue, s.Sun.SdRad));
            Shader.SetGlobalVector(SunDirApp, Dir(SkyRefraction.ApparentDir(s.Sun.DirTrue, f), s.Sun.SdRad));
            Shader.SetGlobalVector(MoonDirTrue, Dir(s.Moon.DirTrue, s.Moon.SdRad));
            Shader.SetGlobalVector(MoonDirApp, Dir(SkyRefraction.ApparentDir(s.Moon.DirTrue, f), s.Moon.SdRad));
            Shader.SetGlobalVector(MoonLight, Dir(s.LightDirection(s.Moon), s.Moon.IlluminatedFraction));
            Shader.SetGlobalVector(ZenithTau, ZenithOpticalDepth);
        }

        public static void PushCamera(in SkyCameraParams c) =>
            Shader.SetGlobalVector(Cam, new Vector4(c.PathGain, c.StarMagOffset, c.IsScope ? 1f : 0f, c.MinStarFootprintPx));

        static Vector4 Dir(Vector3 d, float w) => new Vector4(d.x, d.y, d.z, w);
    }
}
