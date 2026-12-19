using Landfall.Common;
using Landfall.Core;
using UnityEngine;

namespace Landfall.Sky
{
    /// <summary>
    /// Poses the sky directly from DebugHooks keys, for screenshots and renderer tests. It places bodies where the
    /// keys say; it does no astronomy. SkyRoot uses it in place of WorldSkySource while any sky.* key is set.
    ///   sky.&lt;body&gt;alt, sky.&lt;body&gt;az   true altitude and azimuth, degrees (body = sun, moon, venus, mars, jupiter,
    ///                                saturn). A body is drawn only when its alt key is set; the Sun defaults to 30 / 135.
    ///   sky.moonfrac                 Moon illuminated fraction 0..1 (default 1)
    ///   sky.starrot                  x:y:z Euler degrees of an arbitrary equator-to-world test rotation; stars are
    ///                                drawn only when it is set
    ///   sky.exposure, sky.limmag, sky.contrast   override the exposure model and Core's visibility model
    /// Sizes and magnitudes are the real ones for World's time; dip, height of eye and refraction come from World.
    /// </summary>
    sealed class SkyDebugSource : ISkyInputSource
    {
        public const string KeyPrefix = "sky.";
        static readonly string[] Names = { "sun", "moon", "venus", "mars", "jupiter", "saturn" };

        readonly World m_World;

        public SkyDebugSource(World world) => m_World = world;

        public SkyInputs Read()
        {
            World w = m_World;
            SkyFrame f = w.Frame;
            var s = new SkyInputs
            {
                Sun = Body(f, 0, 30.0, 135.0),
                Moon = Body(f, 1, double.NaN, 0.0),
                Venus = Body(f, 2, double.NaN, 0.0),
                Mars = Body(f, 3, double.NaN, 0.0),
                Jupiter = Body(f, 4, double.NaN, 0.0),
                Saturn = Body(f, 5, double.NaN, 0.0),
                EquatorToWorld = Matrix4x4.identity,
                DipRad = (float)(f.DipArcmin / 60.0 * Angles.DegToRad),
                HeightOfEyeM = (float)f.HeightOfEyeM,
                SeaLevelY = (float)-w.DeckHeightM,
                RefractionF = (float)(Corrections.RefractionFactor(w.TemperatureC, w.PressureHpa) * w.RefractionScale),
                TimeSec = Time.time,
            };
            s.Moon.IlluminatedFraction = (float)DebugHooks.GetDouble("sky.moonfrac", 1.0);

            string rot = DebugHooks.Get("sky.starrot");
            if (rot != null)
            {
                string[] p = rot.Split(':');
                float x = 0f, y = 0f, z = 0f;
                bool ok = p.Length == 3
                          && float.TryParse(p[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out x)
                          && float.TryParse(p[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out y)
                          && float.TryParse(p[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out z);
                if (ok)
                {
                    s.StarsPresent = true;
                    s.EquatorToWorld = Matrix4x4.Rotate(Quaternion.Euler(x, y, z));
                }
            }

            double sunAlt = s.Sun.Present ? s.Sun.AltTrueDeg : -90.0;
            double moonAlt = s.Moon.Present ? s.Moon.AltTrueDeg : -90.0;
            double moonFrac = s.Moon.Present ? s.Moon.IlluminatedFraction : 0.0;
            s.LimitingMagnitude = (float)DebugHooks.GetDouble("sky.limmag", Visibility.LimitingMagnitude(sunAlt, moonAlt, moonFrac));
            s.HorizonContrast = (float)DebugHooks.GetDouble("sky.contrast", Visibility.HorizonContrast(sunAlt, moonAlt, moonFrac));
            s.Exposure = (float)DebugHooks.GetDouble("sky.exposure", double.NaN);
            return s;
        }

        static BodyInput Body(SkyFrame f, int i, double defaultAlt, double defaultAz)
        {
            double alt = DebugHooks.GetDouble("sky." + Names[i] + "alt", defaultAlt);
            if (double.IsNaN(alt)) return default;
            double az = DebugHooks.GetDouble("sky." + Names[i] + "az", defaultAz);
            double ca = Angles.Cosd(alt);
            return new BodyInput
            {
                Present = true,
                DirTrue = new Vector3((float)(Angles.Sind(az) * ca), (float)Angles.Sind(alt), (float)(Angles.Cosd(az) * ca)),
                SdRad = (float)(f.Bodies[i].SdArcmin / 60.0 * Angles.DegToRad),
                Magnitude = (float)f.Bodies[i].Magnitude,
                IlluminatedFraction = 1f,
            };
        }
    }
}
