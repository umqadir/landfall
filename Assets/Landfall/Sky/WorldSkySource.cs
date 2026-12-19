using Landfall.Common;
using Landfall.Core;
using UnityEngine;
using CoreSky = Landfall.Core.Sky;

namespace Landfall.Sky
{
    /// <summary>
    /// The real sky: SkyInputs from World.Frame, Core's sky for the true position, time and live height of eye. Star
    /// directions come from World.Stars (read by StarRenderer), rotated by the frame's equator-to-world matrix.
    /// SkyRoot uses SkyDebugSource instead while any of its sky.* keys is set.
    /// </summary>
    sealed class WorldSkySource : ISkyInputSource
    {
        readonly World m_World;

        public WorldSkySource(World world) => m_World = world;

        public SkyInputs Read()
        {
            World w = m_World;
            SkyFrame f = w.Frame;
            return new SkyInputs
            {
                Sun = Body(f, 0), Moon = Body(f, 1), Venus = Body(f, 2),
                Mars = Body(f, 3), Jupiter = Body(f, 4), Saturn = Body(f, 5),
                StarsPresent = true,
                EquatorToWorld = f.EquatorToWorld,
                DipRad = (float)(f.DipArcmin / 60.0 * Angles.DegToRad),
                HeightOfEyeM = (float)f.HeightOfEyeM,
                SeaLevelY = (float)-w.DeckHeightM,
                RefractionF = (float)(Corrections.RefractionFactor(w.TemperatureC, w.PressureHpa) * w.RefractionScale),
                Exposure = float.NaN,
                LimitingMagnitude = (float)f.LimitingMagnitude,
                HorizonContrast = (float)f.HorizonContrast,
                TimeSec = Time.time,
            };
        }

        /// <summary>Topocentric, unrefracted direction (the shaders refract) and the disc as seen from here.</summary>
        static BodyInput Body(SkyFrame f, int i)
        {
            BodyState b = f.Bodies[i];
            Vec3d d = CoreSky.Direction(b.AltTrueDeg, b.AzimuthDeg);
            return new BodyInput
            {
                Present = true,
                DirTrue = new Vector3((float)d.X, (float)d.Y, (float)d.Z),
                SdRad = (float)(b.SdTopocentricArcmin / 60.0 * Angles.DegToRad),
                Magnitude = (float)b.Magnitude,
                IlluminatedFraction = (float)b.IlluminatedFraction,
            };
        }
    }
}
