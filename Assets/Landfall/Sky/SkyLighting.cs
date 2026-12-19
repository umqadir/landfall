using UnityEngine;
using UnityEngine.Rendering;

namespace Landfall.Sky
{
    /// <summary>
    /// Lighting for solid objects, from the same sky the background draws: one directional light (the Sun while it
    /// gives more direct light than the Moon, else the Moon) and trilight ambient, both already multiplied by the
    /// exposure so URP Lit materials come out display-referred like the sky. URP Lit computes albedo x light colour x
    /// N.L and albedo x ambient, so the light colour is E/pi (Lambert) and the ambient colours are irradiance/pi.
    /// No shadows.
    /// </summary>
    sealed class SkyLighting
    {
        /// <summary>Direct light swaps between Sun and Moon by fading the stronger one out and the other in across
        /// this ratio of their illuminances (natural log), so direction never jumps while lit.</summary>
        const float HandOverLogRatio = 1.386f;   // ln 4

        readonly Light m_Light;

        public SkyLighting(Transform parent)
        {
            var go = new GameObject("Sky Light");
            go.transform.SetParent(parent, false);
            m_Light = go.AddComponent<Light>();
            m_Light.type = LightType.Directional;
            m_Light.shadows = LightShadows.None;
            m_Light.color = Color.black;
            m_Light.intensity = 0f;
            RenderSettings.ambientMode = AmbientMode.Trilight;
        }

        /// <param name="sunE">Sun's illuminance at the eye facing it (lux, rgb)</param>
        /// <param name="moonE">the same for the Moon</param>
        /// <param name="skyUp">sky light on a horizontal surface facing up (lux)</param>
        /// <param name="skyVertical">sky light on a vertical surface, mean over facing azimuths (lux)</param>
        /// <param name="downwelling">all light on the sea surface (lux)</param>
        public void Apply(in SkyInputs s, Vector3 sunE, Vector3 moonE, Vector3 skyUp, Vector3 skyVertical, Vector3 downwelling)
        {
            float exposure = s.Exposure;
            float ys = Luma(sunE), ym = Luma(moonE);
            bool sunLeads = ys >= ym;
            float r = Mathf.Log(Mathf.Max(ys, 1e-30f) / Mathf.Max(ym, 1e-30f));
            float fade = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(Mathf.Abs(r) / HandOverLogRatio));
            Vector3 e = (sunLeads ? sunE : moonE) * fade;
            Vector3 dir = sunLeads ? SkyRefraction.ApparentDir(s.Sun.DirTrue, s.RefractionF) : SkyRefraction.ApparentDir(s.Moon.DirTrue, s.RefractionF);
            Vector3 c = e * (exposure / Mathf.PI);
            float m = Mathf.Max(c.x, Mathf.Max(c.y, c.z));
            if (m > 0f && dir.sqrMagnitude > 0.5f)
            {
                m_Light.enabled = true;
                m_Light.transform.rotation = Quaternion.LookRotation(-dir);
                m_Light.color = new Color(c.x / m, c.y / m, c.z / m).gamma;
                m_Light.intensity = m;
            }
            else
            {
                m_Light.intensity = 0f;
                m_Light.enabled = false;
            }

            // Sea seen from above: Lambertian at the sea albedo of the atmosphere model.
            Vector3 sea = downwelling * (Atmosphere.SeaAlbedo / Mathf.PI);
            RenderSettings.ambientSkyColor = Display(skyUp / Mathf.PI, exposure);
            RenderSettings.ambientEquatorColor = Display(skyVertical / Mathf.PI + 0.5f * sea, exposure);
            RenderSettings.ambientGroundColor = Display(sea, exposure);
        }

        static float Luma(Vector3 v) => 0.2126f * v.x + 0.7152f * v.y + 0.0722f * v.z;

        static Color Display(Vector3 luminance, float exposure) =>
            new Color(luminance.x * exposure, luminance.y * exposure, luminance.z * exposure).gamma;
    }
}
